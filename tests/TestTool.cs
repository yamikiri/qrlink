using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using QrLink;

/// <summary>Test helper: turns each line of a UTF-8 file into a PBM picture made by the real encoder.</summary>
internal static class TestTool
{
    private static int failures;

    private static void Check(bool ok, string what)
    {
        if (ok) return;
        failures++;
        Console.WriteLine("FAIL " + what);
    }

    private static int Main(string[] args)
    {
        if (args[0] == "encode") return Encode(args[1], args[2]);
        if (args[0] == "image") return PackImage(args);
        return Rules();
    }

    /// <summary>image input.png folder text|photo|auto level qr-version: writes the codes, one per line, and the expected picture.</summary>
    private static int PackImage(string[] args)
    {
        using (Bitmap source = new Bitmap(args[1]))
        {
            int width, height;
            int[] rgb = Pictures.Pixels(source, source.Size, out width, out height);
            bool text = args[3] == "auto" ? ImageCodec.LooksLikeText(rgb, width, height) : args[3] == "text";
            PackedImage packed = ImageCodec.Pack(rgb, width, height, text, int.Parse(args[4]));
            List<string> codes = ImageCodes.Split(packed.Data, int.Parse(args[5]));
            File.WriteAllLines(Path.Combine(args[2], "codes.txt"), codes.ToArray());
            using (Bitmap expected = Pictures.FromPixels(packed.Restored, width, height)) expected.Save(Path.Combine(args[2], "expected.png"));
            for (int i = 0; i < codes.Count; i++) WritePbm(Path.Combine(args[2], i.ToString("D4") + ".pbm"), QrCode.EncodeAlphanumeric(codes[i], int.Parse(args[5])));
            Console.WriteLine((text ? "text " : "photo ") + width + "x" + height + " " + packed.Data.Length + " bytes, " + codes.Count + " codes");
        }
        return 0;
    }

    private static int Encode(string input, string folder)
    {
        int n = 0;
        foreach (string line in File.ReadAllLines(input, new UTF8Encoding(false)))
        {
            QrCode qr = QrCode.TryEncode(line);
            string name = Path.Combine(folder, (n++).ToString("D4"));
            if (qr == null) { File.WriteAllText(name + ".none", ""); continue; }
            WritePbm(name + ".pbm", qr);
        }
        return 0;
    }

    private static void WritePbm(string file, QrCode qr)
    {
        const int scale = 4, border = 4;
        int size = (qr.Size + border * 2) * scale;
        StringBuilder sb = new StringBuilder("P1\n# " + qr.Version + " " + qr.Level + "\n" + size + " " + size + "\n");
        for (int y = 0; y < size; y++)
        {
            int r = y / scale - border;
            for (int x = 0; x < size; x++)
            {
                int c = x / scale - border;
                bool dark = r >= 0 && c >= 0 && r < qr.Size && c < qr.Size && qr.IsDark(r, c);
                sb.Append(dark ? '1' : '0');
            }
            sb.Append('\n');
        }
        File.WriteAllText(file, sb.ToString());
    }

    private static int Rules()
    {
        string url;
        string[] good = {
            "https://example.com/?a=1&b=2%20x#top", "http://example.com", "HTTPS://EXAMPLE.COM/",
            "https://例え.jp/パス?q=台灣&x=é", "https://example.com/\U0001F600", "https://example.com/a\"b", "https://example.com/%22%26calc"
        };
        foreach (string s in good) Check(Links.TryAccept(s, out url) && url == s, "accept " + s);
        string[] bad = {
            null, "", "https://", "file:///C:/Windows/System32/calc.exe", "javascript:alert(1)", "calc.exe", "--flag",
            "https://example.com/\n--flag", "https://example.com/\0", "https://example.com/\uD800", "https://example.com/" + new string('a', 32000)
        };
        foreach (string s in bad) Check(!Links.TryAccept(s, out url), "refuse " + s);

        Check(Links.FindIn("https://example.com/?a=1&b=2") == "https://example.com/?a=1&b=2", "copied link");
        Check(Links.FindIn("  看這個 https://例え.jp/台灣?q=1\r\nthanks") == "https://例え.jp/台灣?q=1", "link in a message");
        Check(Links.FindIn("HTTP://A.B/ http://c.d/") == "HTTP://A.B/", "first of two links");
        foreach (string s in new string[] { null, "", "hello", "example.com", "file:///C:/a.txt", "https://", "javascript:alert(1)" })
            Check(Links.FindIn(s) == null, "no link in " + s);

        string link = "https://example.com/?a=\" --uninstall \"&b=%1";
        Check(Links.FromCommandLine("\"C:\\a b\\QrLink.exe\" --url " + link) == link, "raw command line");
        Check(Links.FromCommandLine("C:\\QrLink.exe --url " + link) == link, "raw command line, unquoted program");
        Check(Links.FromCommandLine("\"C:\\a b\\QrLink.exe\" --install") == null, "no link");
        Check(Links.FromCommandLine("\"C:\\a b\\QrLink.exe\"") == null, "empty command line");

        Check(Links.QuoteArgument("a\\\"b\\") == "\"a\\\\\\\"b\\\\\"", "quoting");
        Check(Browsers.ProgramIn("\"C:\\x y\\b.exe\" --f \"%1\"") == "C:\\x y\\b.exe", "quoted command");
        Check(Browsers.ProgramIn("C:\\x y\\b.exe -- %1") == "C:\\x y\\b.exe", "unquoted command");

        LoopGuard guard = new LoopGuard();
        DateTime t = new DateTime(2026, 1, 1);
        for (int i = 0; i < 5; i++) Check(guard.Allow("https://a/", t.AddSeconds(i)), "repeat " + i);
        Check(!guard.Allow("https://a/", t.AddSeconds(5)), "sixth repeat is stopped");
        Check(guard.Allow("https://b/", t.AddSeconds(5)), "another link still opens");
        Check(guard.Allow("https://a/", t.AddSeconds(30)), "same link later still opens");

        Console.WriteLine(failures == 0 ? "All rule checks passed." : failures + " rule checks failed.");
        return failures == 0 ? 0 : 1;
    }
}
