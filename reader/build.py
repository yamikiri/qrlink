"""Puts the reader page and its scripts into one file that works offline.

Usage: python3 build.py folder-of-zxing-wasm output.html
Get the first with: npm pack zxing-wasm@3.1.9, then unpack it.
"""
import base64, pathlib, re, sys
here, zxing = pathlib.Path(__file__).parent, pathlib.Path(sys.argv[1])
scripts = {
    "zxing-reader.js": (zxing / "dist/iife/reader/index.js").read_text("utf-8"),
    "zxing-wasm-data.js": 'const ZXING_WASM = "' + base64.b64encode((zxing / "dist/reader/zxing_reader.wasm").read_bytes()).decode() + '";',
    "codec.js": (here / "codec.js").read_text("utf-8"),
}
page = (here / "index.html").read_text("utf-8")
page = re.sub(r'<script src="([^"]+)"></script>', lambda m: "<script>\n" + scripts[m[1]].replace("</script", "<\\/script") + "\n</script>", page)
pathlib.Path(sys.argv[2]).write_text(page, "utf-8")
