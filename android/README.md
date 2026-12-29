# QrLink Reader for Android

Scans the image codes that QrLink shows on a Windows PC, restores the image and saves it on the phone. It also reads QrLink's link codes. It needs Android 10 or later. It has no internet permission, so it works offline and cannot send images anywhere.

## Install

1. On the phone, download `QrLinkReader.apk` from the [latest release](https://github.com/yamikiri/qrlink/releases/latest) and open it. You can also build it yourself with `build.sh` (see **Source**), but an app signed with another key does not install over this one.
2. Allow your browser or file app to install apps when Android asks. The app is not from Google Play, so Android may show a warning.
3. Open **QrLink Reader** and allow the camera.

## Use

1. In QrLink on the PC, open an image and select **Next** to pass the first code, which only opens the web reader.
2. Point the phone at each code. Use **Next** or **Play** on the PC. The order does not matter.
3. When the image appears, select **Save image**. It is stored as a PNG in Pictures/QrLink and shows in the gallery.

For a link, point the phone at the link's code in QrLink, then select **Open link** or **Copy link**.

## Source

- `src` is the Android part: camera permission, photo picker and saving.
- `assets/index.html` is the screen. `assets/codec.js` is a copy of `reader/codec.js` in QrLink; change them together.
- `build.sh` builds the app on Ubuntu or Debian. Its first lines list the tools and the signing settings.
- ZXing-C++ (Apache License 2.0) from zxing-wasm 3.1.9 (MIT) reads the codes. See `assets/licenses`.
