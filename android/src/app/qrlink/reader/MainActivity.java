package app.qrlink.reader;

import android.Manifest;
import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Bundle;
import android.provider.MediaStore;
import android.util.Base64;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.webkit.JavascriptInterface;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.Arrays;

/** Shows the reader page that is inside the app and gives it the camera, the photo picker and a way to save. */
public class MainActivity extends Activity {
    /** Google reserves this host for files inside an app. Browsers give the camera only to https pages. */
    private static final String HOST = "appassets.androidplatform.net";
    private static final int ASK_CAMERA = 1, PICK_PHOTOS = 2;

    private WebView web;
    private PermissionRequest cameraRequest;
    private ValueCallback<Uri[]> photoRequest;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        web = new WebView(this);
        web.setBackgroundColor(getColor(R.color.page));
        setContentView(web);
        WebSettings settings = web.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(true); // the photos that the person picks
        settings.setMediaPlaybackRequiresUserGesture(false); // the camera preview starts by itself
        web.addJavascriptInterface(new Bridge(), "QrLinkApp");
        web.setWebViewClient(new Pages());
        web.setWebChromeClient(new Requests());
        web.loadUrl("https://" + HOST + "/index.html");
    }

    @Override
    protected void onStop() {
        web.onPause();
        super.onStop();
    }

    @Override
    protected void onStart() {
        super.onStart();
        web.onResume();
    }

    @Override
    protected void onDestroy() {
        ((ViewGroup) web.getParent()).removeView(web);
        web.destroy();
        super.onDestroy();
    }

    /** Serves the page from the app's own files and refuses everything else. */
    private final class Pages extends WebViewClient {
        @Override
        public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
            Uri uri = request.getUrl();
            String name = uri.getLastPathSegment();
            if (HOST.equals(uri.getHost()) && name != null && uri.getPathSegments().size() == 1) {
                try {
                    String type = name.endsWith(".html") ? "text/html" : name.endsWith(".js") ? "text/javascript"
                            : name.endsWith(".wasm") ? "application/wasm" : "application/octet-stream";
                    return new WebResourceResponse(type, type.startsWith("text/") ? "utf-8" : null, getAssets().open(name));
                } catch (IOException e) {
                    // Not a file of this app: answered below.
                }
            }
            String scheme = uri.getScheme();
            if ("blob".equals(scheme) || "data".equals(scheme) || "content".equals(scheme)) return null;
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not found", null, new ByteArrayInputStream(new byte[0]));
        }

        // Overrides the method that Android 7 added; the Android 6 library used to build does not know it.
        public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            return true;
        }
    }

    private final class Requests extends WebChromeClient {
        @Override
        public void onPermissionRequest(PermissionRequest request) {
            boolean camera = HOST.equals(request.getOrigin().getHost())
                    && Arrays.asList(request.getResources()).contains(PermissionRequest.RESOURCE_VIDEO_CAPTURE);
            if (!camera) {
                request.deny();
            } else if (checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                allowCamera(request);
            } else {
                if (cameraRequest != null) cameraRequest.deny();
                cameraRequest = request;
                requestPermissions(new String[] { Manifest.permission.CAMERA }, ASK_CAMERA);
            }
        }

        @Override
        public void onPermissionRequestCanceled(PermissionRequest request) {
            if (request == cameraRequest) cameraRequest = null;
        }

        @Override
        public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback, FileChooserParams params) {
            if (photoRequest != null) photoRequest.onReceiveValue(null);
            photoRequest = callback;
            Intent pick = new Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("image/*")
                    .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
            try {
                startActivityForResult(pick, PICK_PHOTOS);
            } catch (ActivityNotFoundException e) {
                photoRequest = null;
                return false;
            }
            return true;
        }
    }

    private static void allowCamera(PermissionRequest request) {
        request.grant(new String[] { PermissionRequest.RESOURCE_VIDEO_CAPTURE });
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        if (code != ASK_CAMERA || cameraRequest == null) return;
        PermissionRequest request = cameraRequest;
        cameraRequest = null;
        if (results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) allowCamera(request);
        else request.deny();
    }

    @Override
    protected void onActivityResult(int code, int result, Intent data) {
        if (code != PICK_PHOTOS || photoRequest == null) return;
        Uri[] picked = null;
        if (result == RESULT_OK && data != null) {
            if (data.getClipData() != null) {
                picked = new Uri[data.getClipData().getItemCount()];
                for (int i = 0; i < picked.length; i++) picked[i] = data.getClipData().getItemAt(i).getUri();
            } else if (data.getData() != null) {
                picked = new Uri[] { data.getData() };
            }
        }
        photoRequest.onReceiveValue(picked);
        photoRequest = null;
    }

    /** Puts a PNG file into the phone's Pictures/QrLink folder, where the gallery finds it. */
    static void savePicture(ContentResolver store, byte[] png, String name) throws IOException {
        ContentValues values = new ContentValues();
        values.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
        values.put(MediaStore.MediaColumns.MIME_TYPE, "image/png");
        values.put("relative_path", "Pictures/QrLink"); // MediaColumns.RELATIVE_PATH, new in Android 10
        values.put("is_pending", 1); // MediaColumns.IS_PENDING, new in Android 10
        Uri uri = store.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values);
        if (uri == null) throw new IOException("the phone's storage did not accept the image");
        try {
            OutputStream out = store.openOutputStream(uri);
            if (out == null) throw new IOException("the phone's storage did not open");
            try {
                out.write(png);
            } finally {
                out.close();
            }
            ContentValues ready = new ContentValues();
            ready.put("is_pending", 0);
            store.update(uri, ready, null, null);
        } catch (IOException e) {
            store.delete(uri, null, null);
            throw e;
        }
    }

    /** What the page can call. Only the app's own page is ever loaded, so nothing else can reach it. */
    private final class Bridge {
        /** Returns an empty text when the image was saved, otherwise the reason that it was not. */
        @JavascriptInterface
        public String save(String base64, String name) {
            try {
                savePicture(getContentResolver(), Base64.decode(base64, Base64.DEFAULT), name.replaceAll("[^A-Za-z0-9._-]", "_"));
                return "";
            } catch (IOException | RuntimeException e) {
                return String.valueOf(e.getMessage());
            }
        }

        /** Opens a scanned web link in the phone's browser, or in the app that handles that address. */
        @JavascriptInterface
        public void open(String url) {
            final Uri uri = Uri.parse(url);
            if (!"https".equals(uri.getScheme()) && !"http".equals(uri.getScheme())) return;
            runOnUiThread(new Runnable() {
                @Override
                public void run() {
                    try {
                        startActivity(new Intent(Intent.ACTION_VIEW, uri).addCategory(Intent.CATEGORY_BROWSABLE));
                    } catch (ActivityNotFoundException e) {
                        Toast.makeText(MainActivity.this, R.string.no_browser, Toast.LENGTH_LONG).show();
                    }
                }
            });
        }

        @JavascriptInterface
        public void copy(final String text) {
            runOnUiThread(new Runnable() {
                @Override
                public void run() {
                    getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("QrLink", text));
                }
            });
        }
    }
}
