using System;
using System.Text;
using System.Text.RegularExpressions;

namespace QrLink
{
    /// <summary>Rules for links that come from outside. A link is untrusted text.</summary>
    public static class Links
    {
        private const int MaxLength = 32000; // Windows limits a whole command line to 32,767 characters

        /// <summary>
        /// Accepts only http and https links and returns them unchanged. Anything that could not be
        /// passed on exactly as it arrived (control characters, broken Unicode) is refused.
        /// </summary>
        public static bool TryAccept(string raw, out string url)
        {
            url = null;
            if (raw == null) return false;
            string s = raw.Trim(' ');
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);

            int prefix;
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) prefix = 8;
            else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) prefix = 7;
            else return false;
            if (s.Length == prefix || s.Length > MaxLength) return false;

            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsControl(s[i])) return false;
                if (char.IsHighSurrogate(s[i]))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false;
                    i++;
                }
                else if (char.IsLowSurrogate(s[i])) return false;
            }
            url = s;
            return true;
        }

        /// <summary>Returns the first web link in copied text, such as a chat message, or null.</summary>
        public static string FindIn(string text)
        {
            Match match = Regex.Match(text ?? "", @"https?://\S+", RegexOptions.IgnoreCase);
            string url;
            return match.Success && TryAccept(match.Value, out url) ? url : null;
        }

        /// <summary>
        /// Returns everything after "--url " in the raw command line, or null. The raw text is used
        /// so that quotes and spaces in a link cannot turn into extra arguments.
        /// </summary>
        public static string FromCommandLine(string commandLine)
        {
            int i = 0;
            if (commandLine.StartsWith("\"", StringComparison.Ordinal))
            {
                i = commandLine.IndexOf('"', 1);
                if (i < 0) return null;
                i++;
            }
            else
            {
                while (i < commandLine.Length && commandLine[i] != ' ') i++;
            }
            string rest = commandLine.Substring(i).TrimStart(' ');
            const string option = "--url ";
            return rest.StartsWith(option, StringComparison.Ordinal) ? rest.Substring(option.Length) : null;
        }

        /// <summary>Quotes one argument so that the receiving program reads back exactly this text.</summary>
        public static string QuoteArgument(string value)
        {
            StringBuilder sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') sb.Append('\\', backslashes * 2 + 1);
                else sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', backslashes * 2);
            return sb.Append('"').ToString();
        }
    }

    /// <summary>
    /// Last line of defence against a loop: if the same link keeps coming back quickly, stop opening it.
    /// </summary>
    public sealed class LoopGuard
    {
        public const int MaxRepeats = 5;
        public static readonly TimeSpan Period = TimeSpan.FromSeconds(10);

        private string last;
        private DateTime first;
        private int count;

        /// <summary>Records one arrival. Returns false when the link should not be opened again.</summary>
        public bool Allow(string url, DateTime now)
        {
            if (url != last || now - first > Period || now < first)
            {
                last = url;
                first = now;
                count = 0;
            }
            count++;
            return count <= MaxRepeats;
        }
    }
}
