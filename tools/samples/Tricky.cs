// Header line one
// Header line two

// After blank: same block
using System; // trailing using

namespace N
{
    /* single-line block */
    /* multi
       line block */
    /** delimited doc
     *  second */
    /**/
    class C
    {
        string a = "// NOT a comment";
        string b = @"verbatim // NOT
            /* still NOT */ "" quote";
        string c = $"interp {x /* YES hole comment */ + "}//NOT"} // NOT";
        string d = $@"iv {{ // NOT }} {y} // NOT";
        string e = """
            raw // NOT
            /* NOT */
            """;
        string f = $$"""
            {{ z /* YES raw hole */ }} { // NOT }
            """;
        char g = '"'; // YES after char quote
        char h = '\''; // YES after escaped char
        string url = "http://example.com"; // YES trailing
        int i = 1; /* YES inline */ int j = 2;
        //// YES four slashes is a line comment
        /// <summary>doc</summary>
        /// <remarks>r</remarks>

        /// separate doc block
        void M() // YES method trailing
        {
            #region name // NOT a comment
            #endregion
            #if DEBUG // YES directive comment
            #endif
            var s = "unterminated;
            // YES after unterminated string line
            var t = a
                // YES whole-line in expression
                + b;
		// YES tab indented one
		// YES tab indented two
        }
    }
}
// YES last line no newline