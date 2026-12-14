using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MuteComments
{
    /// <summary>
    /// Turns the raw text of a comment into readable plain text for the hover tooltip: comment markers are
    /// stripped, and doc comments are rendered from their XML (falling back to the bare text when the XML
    /// does not parse).
    /// </summary>
    internal static class CommentFormatter
    {
        private const int MaxLength = 4000;
        private static readonly Regex _whitespace = new(@"[ \t\r\n]+", RegexOptions.Compiled);

        public static string Format(string commentText, CommentKind kind, bool isDelimited, bool visualBasic)
        {
            string body = isDelimited
                ? StripDelimiters(commentText)
                : StripLinePrefixes(commentText, kind, visualBasic);

            string result = kind == CommentKind.Doc ? RenderDoc(body) : body;
            result = TrimBlankEdges(result);
            return result.Length > MaxLength ? result.Substring(0, MaxLength) + "\u2026" : result;
        }

        // ---------------------------------------------------------------- stripping comment markers

        private static string StripLinePrefixes(string commentText, CommentKind kind, bool visualBasic)
        {
            char marker = visualBasic ? '\'' : '/';
            var sb = new StringBuilder(commentText.Length);
            foreach (string rawLine in SplitLines(commentText))
            {
                string line = rawLine.TrimStart(' ', '\t');
                if (kind == CommentKind.Doc)
                {
                    if (line.Length >= 3 && line[0] == marker && line[1] == marker && line[2] == marker)
                        line = line.Substring(3);
                }
                else if (line.Length > 0 && line[0] == marker)
                {
                    line = line.TrimStart(marker);
                }
                else if (visualBasic && line.StartsWith("REM", StringComparison.OrdinalIgnoreCase))
                {
                    line = line.Substring(3);
                }

                if (line.StartsWith(" ", StringComparison.Ordinal))
                    line = line.Substring(1);
                sb.Append(line.TrimEnd()).Append('\n');
            }
            return sb.ToString();
        }

        private static string StripDelimiters(string commentText)
        {
            string text = commentText;
            if (text.StartsWith("/**", StringComparison.Ordinal) && !text.StartsWith("/**/", StringComparison.Ordinal))
                text = text.Substring(3);
            else if (text.StartsWith("/*", StringComparison.Ordinal))
                text = text.Substring(2);
            if (text.EndsWith("*/", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 2);

            var sb = new StringBuilder(text.Length);
            bool firstLine = true;
            foreach (string rawLine in SplitLines(text))
            {
                string line = rawLine.Trim(' ', '\t');
                // The conventional " * " gutter on continuation lines.
                if (!firstLine && line.StartsWith("*", StringComparison.Ordinal))
                {
                    line = line.Substring(1);
                    if (line.StartsWith(" ", StringComparison.Ordinal))
                        line = line.Substring(1);
                }
                firstLine = false;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string[] SplitLines(string text) =>
            text.Replace("\r\n", "\n").Split('\n', '\r', '\u0085', '\u2028', '\u2029');

        private static string TrimBlankEdges(string text) => text.Trim('\n', '\r', ' ', '\t');

        // ---------------------------------------------------------------- doc comment XML

        private static string RenderDoc(string body)
        {
            try
            {
                XElement root = XElement.Parse("<doc>" + body + "</doc>", LoadOptions.PreserveWhitespace);
                string rendered = RenderTopLevel(root);
                return rendered.Trim().Length > 0 ? rendered : body;
            }
            catch (Exception)
            {
                return body;
            }
        }

        private static string RenderTopLevel(XElement root)
        {
            var sections = new List<string>();
            var looseText = new StringBuilder();

            void FlushLooseText()
            {
                string text = Tidy(looseText.ToString());
                looseText.Clear();
                if (text.Length > 0)
                    sections.Add(text);
            }

            foreach (XNode node in root.Nodes())
            {
                if (node is XText text)
                {
                    looseText.Append(text.Value);
                    continue;
                }
                if (node is not XElement element)
                    continue;

                string name = element.Name.LocalName.ToLowerInvariant();
                if (IsInline(name))
                {
                    RenderInline(element, looseText);
                    continue;
                }

                FlushLooseText();
                string content = Tidy(RenderChildren(element));
                switch (name)
                {
                    case "summary":
                        if (content.Length > 0) sections.Add(content);
                        break;
                    case "param":
                    case "typeparam":
                        sections.Add(Label((string)element.Attribute("name") ?? name, content));
                        break;
                    case "returns":
                        sections.Add(Label("Returns", content));
                        break;
                    case "value":
                        sections.Add(Label("Value", content));
                        break;
                    case "remarks":
                        sections.Add(Label("Remarks", content));
                        break;
                    case "example":
                        sections.Add(Label("Example", content));
                        break;
                    case "exception":
                        sections.Add(Label("Throws " + ShortCref((string)element.Attribute("cref")), content));
                        break;
                    case "seealso":
                        sections.Add(Label("See also", RenderReference(element)));
                        break;
                    case "inheritdoc":
                        string from = ShortCref((string)element.Attribute("cref"));
                        sections.Add(from.Length > 0 ? "Inherits documentation from " + from : "Inherits documentation");
                        break;
                    default:
                        sections.Add(Label(element.Name.LocalName, content));
                        break;
                }
            }

            FlushLooseText();
            return string.Join("\n", sections);
        }

        private static string Label(string label, string content) =>
            content.Length > 0 ? label + ": " + content : label;

        private static bool IsInline(string name)
        {
            return name switch
            {
                "see" or "paramref" or "typeparamref" or "c" or "para" or "br" or "b" or "i" or "u" or "a" or "em" or "strong" => true,
                _ => false,
            };
        }

        private static string RenderChildren(XElement element)
        {
            var sb = new StringBuilder();
            foreach (XNode node in element.Nodes())
            {
                if (node is XText text)
                    sb.Append(text.Value);
                else if (node is XElement child)
                    RenderInline(child, sb);
            }
            return sb.ToString();
        }

        // '\v' marks an intentional line break; ordinary whitespace (including source newlines) is collapsed by Tidy.
        private static void RenderInline(XElement element, StringBuilder sb)
        {
            switch (element.Name.LocalName.ToLowerInvariant())
            {
                case "see":
                case "seealso":
                    sb.Append(RenderReference(element));
                    break;
                case "paramref":
                case "typeparamref":
                    sb.Append((string)element.Attribute("name"));
                    break;
                case "br":
                    sb.Append('\v');
                    break;
                case "para":
                case "code":
                    sb.Append('\v').Append(RenderChildren(element)).Append('\v');
                    break;
                case "item":
                    sb.Append('\v').Append("\u2022 ").Append(RenderChildren(element));
                    break;
                case "term":
                    sb.Append(RenderChildren(element)).Append(" \u2013 ");
                    break;
                default:
                    sb.Append(RenderChildren(element));
                    break;
            }
        }

        private static string RenderReference(XElement element)
        {
            string inner = Tidy(RenderChildren(element));
            if (inner.Length > 0)
                return inner;

            string target = (string)element.Attribute("cref");
            if (target != null)
                return ShortCref(target);
            return (string)element.Attribute("langword") ?? (string)element.Attribute("href") ?? string.Empty;
        }

        /// <summary>"T:System.Collections.Generic.List{T}" becomes "System.Collections.Generic.List&lt;T&gt;".</summary>
        private static string ShortCref(string cref)
        {
            if (string.IsNullOrWhiteSpace(cref))
                return string.Empty;

            cref = cref.Trim();
            if (cref.Length > 2 && cref[1] == ':')
                cref = cref.Substring(2);
            return cref.Replace('{', '<').Replace('}', '>');
        }

        private static string Tidy(string text)
        {
            IEnumerable<string> lines = text.Split('\v')
                .Select(line => _whitespace.Replace(line, " ").Trim())
                .Where(line => line.Length > 0);
            return string.Join("\n", lines);
        }
    }
}
