# QrLink

QrLink is a small Windows program that you set as the default for web links. When you click a link in another program, it shows a QR code for that link in the corner of the screen and opens the same link in your real browser.

It can also turn an image into a series of QR codes, which a phone reads and joins back into the image.

It makes the QR codes on your computer. It sends links nowhere except to your browser, and images nowhere at all.

## Install

You need Windows 10 or 11. Administrator rights are not needed.

1. Download `QrLink.exe` from the [latest release](https://github.com/yamikiri/qrlink/releases/latest) and run it. It is not signed, so Windows may show a warning. To avoid running a downloaded program, build it yourself: download this repository (**Code**, then **Download ZIP**), extract it and run `build.cmd`, which uses the compiler that is part of Windows.
2. Check that your real browser is selected, then select **Install**. This copies QrLink to `%LOCALAPPDATA%\Programs\QrLink` and registers it for your user account.
3. Select **Open Windows default apps**. In Windows Settings, find QrLink and set it for both **HTTP** and **HTTPS**. Windows does not let a program do this step for you.
4. Click a link in an email or chat program to try it.

If your browser later asks to become the default again, decline.

To update from an earlier version, run the new `QrLink.exe` and select **Reinstall**.

## Use

- The window shows the latest link. Another click replaces the code in the same window.
- Press Esc in the window, or close it, when you are done.
- **Copy link** copies the link. **Settings** lets you change the browser.

## Show a copied link as a QR code

Open the window described in the next section and select **Link from clipboard**. If you copied a whole message, QrLink uses the first link that starts with `http://` or `https://`. It shows the code and does not open the link.

![A copied link in the image window](docs/link-from-clipboard.png)

## Send an image as QR codes

1. Select **Image to QR** in the link window, **Image or link to QR codes...** in Settings, or **QrLink image to QR codes** in the Start menu.
2. Select **Image from clipboard** (or press Ctrl+V, which takes a copied link when there is no image) to use a copied image or a screenshot. You can also open a file or drop one on the window.
3. The first code opens the reader page. Scan it with the phone's normal camera app, and open the link in the phone's browser. If the reader is already installed on the phone, open it from the home screen instead and select **Next**.
4. In QrLink, select **Next** to show image code 1. In the reader, select **Start camera** and point it at the code. When it says that it has the code, select **Next** in QrLink, or press the right arrow key. **Play** moves through the codes by itself. The order does not matter, and the reader shows which codes are still missing. **Show phone reader link** goes back to the first code at any time.

The small picture in QrLink is exactly what the phone will get. Click it to check at full size that the text is readable.

- **Kind**: *Text or screenshot* keeps every pixel in place and reduces the number of colours, so letters stay sharp. *Photo* drops fine detail. *Automatic* chooses for you.
- **Detail**: less detail needs fewer codes.
- **Size**: *Automatic* keeps text at full size and makes photos at most 1,200 pixels on the longer side. For a photo of a page with small print, choose 100% and check the picture.
- **Codes**: if the phone has trouble reading, choose *Easier to scan* or make the window larger.

A 1000 × 640 screenshot takes about 10 codes and a 1920 × 1080 one about 15 to 25, depending on how much is on it. A 512 × 512 photo takes about 15.

The reader page is https://yamikiri.github.io/qrlink-reader/. On an iPhone, open it in Safari, tap Share, then **Add to Home Screen** to use it as an app without a network. For Android there is a separate app, QrLink Reader (`QrLinkReader.apk` in the [latest release](https://github.com/yamikiri/qrlink/releases/latest)); with it, skip the first code. `qr-image-reader.html` in this folder also works without a network, but a page opened from a phone's storage usually cannot use the camera live, so there you take photos of the codes and choose them all.

## Uninstall

1. In Windows Settings, set your real browser as the default for HTTP and HTTPS.
2. In Windows Settings, open **Installed apps** (**Apps & features** on Windows 10) and uninstall QrLink. You can also run QrLink and select **Uninstall**.

If the program is open while you uninstall it, one leftover `QrLink-removed-….exe` stays in your temporary folder. You can delete it.

## Limits

- Links that you click inside a web page stay in that browser, so they do not reach QrLink. Only links opened from other programs do.
- Some Windows features, such as search in the Start menu, open Microsoft Edge directly.
- A link longer than 2,953 bytes does not fit in a QR code. It still opens in the browser.
- Browsers installed from the Microsoft Store may not be in the list. Select **Other...** to look for the program file.

## How it avoids loops

- It starts the saved browser's program file directly and never asks Windows to open the link.
- It refuses to use itself, or a renamed copy of itself, as the browser.
- If the same link arrives more than 5 times in 10 seconds, it stops opening it.

## Safety

A link is treated as untrusted text. Only `http` and `https` links are accepted. The link is passed to the browser as one quoted argument, without a command shell.

## Source and tests

- `src` has the whole program. It uses no outside libraries.
- `reader` has the source of the reader page. `reader/build.py` joins it into `qr-image-reader.html`, together with ZXing-C++ (Apache License 2.0) from zxing-wasm 3.1.9 (MIT), which reads the QR codes. `src/ImageCodec.cs` and `reader/codec.js` must change together.
- `tests/TestTool.cs` checks the link rules and makes QR pictures. `tests/decode_test.py` reads links back with two independent readers, ZXing and ZBar. `tests/restore_test.js` reads image codes back and compares the restored image with the expected one.
- `android` has the source of the Android reader app. `android/assets/codec.js` is a copy of `reader/codec.js`.
- The iPhone reader page is in its own repository, [qrlink-reader](https://github.com/yamikiri/qrlink-reader).
- The licenses of the QR code reader are in `android/assets/licenses`.
