using System;
using System.Collections.Generic;

namespace MuteComments
{
    /// <summary>The three independently switchable kinds of comment.</summary>
    internal enum CommentKind
    {
        /// <summary><c>///</c> and <c>/** */</c> in C#, <c>'''</c> in VB.</summary>
        Doc = 0,

        /// <summary><c>//</c> in C#, <c>'</c> and <c>REM</c> in VB.</summary>
        Line = 1,

        /// <summary><c>/* */</c> in C#.</summary>
        Block = 2,
    }

    /// <summary>One comment (or run of adjacent line comments) and the part of it to hide.</summary>
    internal readonly struct CommentRegion
    {
        public readonly CommentKind Kind;

        /// <summary>True for <c>/* */</c> and <c>/** */</c>; false for comments that run to the end of the line.</summary>
        public readonly bool IsDelimited;

        /// <summary>Position of the comment's first character.</summary>
        public readonly int CommentStart;

        /// <summary>Where the hidden span starts; see <see cref="CommentScanner.BuildRegions"/> for why it is not always <see cref="CommentStart"/>.</summary>
        public readonly int HiddenStart;

        public readonly int End;

        public CommentRegion(CommentKind kind, bool isDelimited, int commentStart, int hiddenStart, int end)
        {
            Kind = kind;
            IsDelimited = isDelimited;
            CommentStart = commentStart;
            HiddenStart = hiddenStart;
            End = end;
        }
    }

    /// <summary>
    /// Finds comments in C# or Visual Basic source with a small hand-written lexer. It only needs to know
    /// where comments are, so everything else is skipped, but strings and character literals have to be
    /// recognized precisely enough that a <c>//</c> or <c>'</c> inside one is not mistaken for a comment.
    /// Synchronous and independent of the language service, so results are available the moment a file opens.
    /// </summary>
    internal sealed class CommentScanner
    {
        private struct Token
        {
            public CommentKind Kind;
            public bool IsDelimited;
            public int Start;
            public int End;
            public int Line;
            public int EndLine;

            /// <summary>Nothing but whitespace precedes the comment on its line.</summary>
            public bool StartsLine;

            /// <summary>Nothing but whitespace lies between the previous comment and this one.</summary>
            public bool FollowsComment;
        }

        // Interpolated strings nest; real code is a few levels deep at most. Past this, braces are treated as text.
        private const int MaxNesting = 64;

        private readonly char[] _text;
        private readonly int _length;
        private readonly bool _visualBasic;
        private readonly List<Token> _tokens = [];

        private int _pos;
        private int _line;
        private int _nesting;
        private bool _lineHasContent;
        private bool _contentSinceComment = true;

        private CommentScanner(char[] text, int length, bool visualBasic)
        {
            _text = text;
            _length = length;
            _visualBasic = visualBasic;
        }

        public static List<CommentRegion> Scan(char[] text, int length, bool visualBasic)
        {
            var scanner = new CommentScanner(text, length, visualBasic);
            if (visualBasic)
                scanner.ScanVisualBasic();
            else
                scanner.ScanCSharp(inInterpolation: false);
            return scanner.BuildRegions();
        }

        // ---------------------------------------------------------------- shared helpers

        private char Peek(int offset)
        {
            int i = _pos + offset;
            return i < _length ? _text[i] : '\0';
        }

        private static bool IsNewLine(char c) =>
            c == '\n' || c == '\r' || c == '\u0085' || c == '\u2028' || c == '\u2029';

        private void ConsumeNewLine()
        {
            _pos += _text[_pos] == '\r' && Peek(1) == '\n' ? 2 : 1;
            _line++;
            _lineHasContent = false;
        }

        private void MarkContent()
        {
            _lineHasContent = true;
            _contentSinceComment = true;
        }

        private void SkipToEndOfLine()
        {
            while (_pos < _length && !IsNewLine(_text[_pos]))
                _pos++;
        }

        private void AddToken(CommentKind kind, bool isDelimited, int start, int startLine, bool startsLine)
        {
            _tokens.Add(new Token
            {
                Kind = kind,
                IsDelimited = isDelimited,
                Start = start,
                End = Math.Min(_pos, _length),
                Line = startLine,
                EndLine = _line,
                StartsLine = startsLine,
                FollowsComment = !_contentSinceComment,
            });
            _lineHasContent = true;
            _contentSinceComment = false;
        }

        // ---------------------------------------------------------------- C#

        /// <summary>
        /// Scans code. Inside an interpolation hole (<c>$"{ ... }"</c>) it returns at the hole's closing
        /// brace, leaving it unconsumed.
        /// </summary>
        private void ScanCSharp(bool inInterpolation)
        {
            int braceDepth = 0;
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (IsNewLine(c)) { ConsumeNewLine(); continue; }
                if (c == ' ' || c == '\t') { _pos++; continue; }

                char next = Peek(1);
                if (c == '/' && next == '/') { CSharpLineComment(); continue; }
                if (c == '/' && next == '*') { CSharpDelimitedComment(); continue; }
                if (c == '#' && !_lineHasContent) { CSharpDirective(); continue; }

                MarkContent();
                switch (c)
                {
                    case '"':
                        CSharpString(dollars: 0, verbatim: false);
                        break;

                    case '\'':
                        CSharpCharLiteral();
                        break;

                    case '@':
                        if (next == '"') { _pos++; CSharpString(dollars: 0, verbatim: true); }
                        else if (next == '$' && Peek(2) == '"') { _pos += 2; CSharpString(dollars: 1, verbatim: true); }
                        else _pos++;
                        break;

                    case '$':
                        int dollars = 1;
                        while (Peek(dollars) == '$') dollars++;
                        char afterDollars = Peek(dollars);
                        if (afterDollars == '"') { _pos += dollars; CSharpString(dollars, verbatim: false); }
                        else if (dollars == 1 && afterDollars == '@' && Peek(2) == '"') { _pos += 2; CSharpString(dollars: 1, verbatim: true); }
                        else _pos += dollars;
                        break;

                    case '{':
                        braceDepth++;
                        _pos++;
                        break;

                    case '}':
                        if (inInterpolation)
                        {
                            if (braceDepth == 0) return;
                            braceDepth--;
                        }
                        _pos++;
                        break;

                    default:
                        _pos++;
                        break;
                }
            }
        }

        private void CSharpLineComment()
        {
            int start = _pos;
            bool startsLine = !_lineHasContent;
            // Exactly three slashes is a doc comment; four or more is an ordinary one.
            bool doc = Peek(2) == '/' && Peek(3) != '/';
            SkipToEndOfLine();
            AddToken(doc ? CommentKind.Doc : CommentKind.Line, false, start, _line, startsLine);
        }

        private void CSharpDelimitedComment()
        {
            int start = _pos;
            int startLine = _line;
            bool startsLine = !_lineHasContent;
            // "/**" opens a doc comment, except that "/**/" is just an empty comment.
            bool doc = Peek(2) == '*' && Peek(3) != '/';
            _pos += 2;
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (c == '*' && Peek(1) == '/') { _pos += 2; break; }
                if (IsNewLine(c)) ConsumeNewLine();
                else _pos++;
            }
            AddToken(doc ? CommentKind.Doc : CommentKind.Block, true, start, startLine, startsLine);
        }

        /// <summary>
        /// The text after these directives is free-form (a region name, an error message), not code,
        /// so a "//" or a quote in it means nothing. Other directives may carry ordinary comments.
        /// </summary>
        private void CSharpDirective()
        {
            MarkContent();
            _pos++;
            while (Peek(0) == ' ' || Peek(0) == '\t')
                _pos++;

            if (AtWord("region") || AtWord("endregion") || AtWord("error") || AtWord("warning"))
                SkipToEndOfLine();
        }

        private bool AtWord(string word)
        {
            for (int i = 0; i < word.Length; i++)
            {
                if (Peek(i) != word[i])
                    return false;
            }
            return !char.IsLetterOrDigit(Peek(word.Length));
        }

        private void CSharpCharLiteral()
        {
            _pos++;
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (c == '\'') { _pos++; return; }
                if (IsNewLine(c)) return;
                _pos += c == '\\' && !IsNewLine(Peek(1)) ? 2 : 1;
            }
        }

        /// <summary>
        /// Called at the opening quote. <paramref name="dollars"/> is the number of '$' before it
        /// (0 = not interpolated).
        /// </summary>
        private void CSharpString(int dollars, bool verbatim)
        {
            int quotes = 0;
            while (Peek(quotes) == '"') quotes++;
            if (!verbatim && quotes >= 3)
            {
                _pos += quotes;
                CSharpRawString(dollars, quotes);
                return;
            }

            _pos++;
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (c == '"')
                {
                    if (verbatim && Peek(1) == '"') { _pos += 2; continue; }
                    _pos++;
                    return;
                }

                if (IsNewLine(c))
                {
                    // An ordinary string cannot span lines. Stopping here keeps a half-typed quote from
                    // swallowing the rest of the file.
                    if (!verbatim) return;
                    ConsumeNewLine();
                    _lineHasContent = true;
                    continue;
                }

                if (c == '\\' && !verbatim)
                {
                    _pos += IsNewLine(Peek(1)) ? 1 : 2;
                    continue;
                }

                if (c == '{' && dollars > 0)
                {
                    if (Peek(1) == '{') { _pos += 2; continue; }
                    _pos++;
                    ScanInterpolation(closingBraces: 1);
                    continue;
                }

                _pos++;
            }
        }

        /// <summary>Called just past the opening quotes of a <c>"""raw"""</c> string.</summary>
        private void CSharpRawString(int dollars, int quotes)
        {
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (c == '"')
                {
                    int run = 0;
                    while (Peek(run) == '"') run++;
                    _pos += run;
                    if (run >= quotes) return;
                    continue;
                }

                if (IsNewLine(c))
                {
                    ConsumeNewLine();
                    _lineHasContent = true;
                    continue;
                }

                if (c == '{' && dollars > 0)
                {
                    // With N dollars a hole opens with N braces; a shorter run is literal text.
                    int run = 0;
                    while (Peek(run) == '{') run++;
                    _pos += run;
                    if (run >= dollars)
                        ScanInterpolation(closingBraces: dollars);
                    continue;
                }

                _pos++;
            }
        }

        private void ScanInterpolation(int closingBraces)
        {
            if (_nesting >= MaxNesting)
                return;

            _nesting++;
            ScanCSharp(inInterpolation: true);
            _nesting--;

            for (int i = 0; i < closingBraces && Peek(0) == '}'; i++)
                _pos++;
            _lineHasContent = true;
        }

        // ---------------------------------------------------------------- Visual Basic

        // Known gap: XML literals are not understood, so an apostrophe in XML literal text reads as a comment.
        private void ScanVisualBasic()
        {
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (IsNewLine(c)) { ConsumeNewLine(); continue; }
                if (c == ' ' || c == '\t') { _pos++; continue; }

                if (c == '\'')
                {
                    int start = _pos;
                    bool startsLine = !_lineHasContent;
                    // A doc comment is exactly three apostrophes and must be the first thing on its line.
                    bool doc = startsLine && Peek(1) == '\'' && Peek(2) == '\'' && Peek(3) != '\'';
                    SkipToEndOfLine();
                    AddToken(doc ? CommentKind.Doc : CommentKind.Line, false, start, _line, startsLine);
                    continue;
                }

                if ((c == 'R' || c == 'r') && AtRemKeyword())
                {
                    int start = _pos;
                    bool startsLine = !_lineHasContent;
                    SkipToEndOfLine();
                    AddToken(CommentKind.Line, false, start, _line, startsLine);
                    continue;
                }

                MarkContent();
                if (c == '"')
                    VisualBasicString();
                else
                    _pos++;
            }
        }

        private bool AtRemKeyword()
        {
            if (char.ToUpperInvariant(Peek(1)) != 'E' || char.ToUpperInvariant(Peek(2)) != 'M')
                return false;

            char after = Peek(3);
            if (!(after == '\0' || after == ' ' || after == '\t' || IsNewLine(after)))
                return false;

            // Must start a statement, which rules out identifiers ending in "rem" and member access (x.Rem).
            if (_pos == 0)
                return true;
            char before = _text[_pos - 1];
            return before == ' ' || before == '\t' || before == ':' || IsNewLine(before);
        }

        private void VisualBasicString()
        {
            _pos++;
            while (_pos < _length)
            {
                char c = _text[_pos];
                if (c == '"')
                {
                    if (Peek(1) == '"') { _pos += 2; continue; }
                    _pos++;
                    return;
                }

                if (IsNewLine(c))
                {
                    ConsumeNewLine();
                    _lineHasContent = true;
                    continue;
                }

                _pos++;
            }
        }

        // ---------------------------------------------------------------- regions

        private List<CommentRegion> BuildRegions()
        {
            var regions = new List<CommentRegion>(_tokens.Count);
            for (int i = 0; i < _tokens.Count; i++)
            {
                Token first = _tokens[i];
                Token last = first;

                // Whole-line comments of one kind that follow each other form a single block. Ordinary
                // comments also merge across blank lines, because the language service groups them the same
                // way; doc comments do not, because a blank line ends a doc comment.
                if (!first.IsDelimited && first.StartsLine)
                {
                    while (i + 1 < _tokens.Count)
                    {
                        Token next = _tokens[i + 1];
                        bool joins = !next.IsDelimited && next.StartsLine && next.FollowsComment && next.Kind == first.Kind
                            && (first.Kind == CommentKind.Line || next.Line == last.Line + 1);
                        if (!joins)
                            break;
                        last = next;
                        i++;
                    }
                }

                int start = first.Start;
                int end = last.End;
                bool multiLine = last.EndLine > first.Line;

                // The language service publishes its own outlining region for every multi-line comment,
                // spanning exactly [start, end], and the outlining manager silently drops the second of two
                // regions with identical spans. Ours must therefore differ whenever the comment spans lines:
                // swallow the space before it if there is one, otherwise leave its opening characters visible.
                // (Extending left also keeps ours enclosing theirs, never partially overlapping it.)
                int hiddenStart;
                if (start > 0 && _text[start - 1] == ' ')
                    hiddenStart = start - 1;
                else if (!multiLine)
                    hiddenStart = start;
                else
                    hiddenStart = start + PrefixLength(first);

                if (end > hiddenStart)
                    regions.Add(new CommentRegion(first.Kind, first.IsDelimited, start, hiddenStart, end));
            }
            return regions;
        }

        private int PrefixLength(Token token)
        {
            if (token.Kind == CommentKind.Doc)
                return 3;                                    //  ///   '''   /**
            if (!_visualBasic)
                return 2;                                    //  //    /*
            return _text[token.Start] == '\'' ? 1 : 3;       //  '     REM
        }
    }
}
