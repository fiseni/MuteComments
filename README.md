# Mute Comments

A Visual Studio extension that hides comments in C# and Visual Basic. Each hidden comment collapses to a
small 💬 marker, so the code reads without the comment text.

Built for and tested on Visual Studio 2026 (18.x), and installs only there. Visual Studio 2022 is not
supported: the extension has not been tested on it.

> [!NOTE]
> The idea is based on the [NoComment](https://marketplace.visualstudio.com/items?itemName=3dGrabber.NoComment) extension, which is no longer maintained. This extension is a complete rewrite, with a different approach to hiding comments and a different user interface. Credit to the original author for the idea.

## What gets hidden

Three kinds of comment, each with its own switch (all on by default):

| Kind | C# | Visual Basic | Shortcut |
| --- | --- | --- | --- |
| Line comments | `//` | `'` and `REM` | `Ctrl+Num /`, `Num /` |
| Block comments | `/* */` | – | `Ctrl+Num /`, `Num *` |
| XML doc comments | `///` and `/** */` | `'''` | `Ctrl+Num *`, `Num *` |
| **All of the above** | | | `Ctrl+Shift+Num -` |

The *all* switch hides everything unless everything is already hidden, in which case it shows everything.
So from any mixed state, one press hides all comments and a second press shows them all.

The shortcuts all use the numpad; the three per-kind chords are those NoComment used. To use other keys,
rebind `Edit.ToggleAllCommentHiding`, `Edit.ToggleLineCommentHiding`, `Edit.ToggleBlockCommentHiding` and
`Edit.ToggleXmlDocCommentHiding` under `Tools > Options > Keyboard`.

The same four switches are on the **Mute Comments** toolbar (`All`, `//`, `/* */`, `///`), which appears
whenever a text editor is active, and under `Edit > Mute Comments`. A highlighted button or a check mark
means that kind is hidden. The toolbar can be turned off under `View > Toolbars`. The choices are remembered.

## Using it

- Comments are hidden as soon as a file opens: trailing and inline comments turn into a marker in place,
  whole-line comments into a marker on a line of its own. Adjacent comment lines share one marker.
- **Read one:** hover the 💬 marker for the comment as plain text.
- **Edit one:** double-click the marker (or use the `>` in the outlining margin). It collapses again when
  the caret leaves the comment.
- A comment you are typing stays open until you move away from it. Typing at the end of a line that has a
  hidden trailing comment reveals it, because that text becomes part of the comment.

A multi-line comment that starts at the beginning of a line, or after a tab, keeps its opening characters
visible (`//💬`, `///💬`, `/*💬`).

Comments are hidden through Visual Studio's outlining, so it has to be on. While outlining is stopped
(`Edit > Outlining > Stop Outlining`, `Ctrl+M, Ctrl+P`) comments are shown whatever the switches say; they
are hidden again as soon as outlining is restarted.

Known gap: Visual Basic XML literals are not understood, so an apostrophe inside XML literal text is taken
for the start of a comment.

## Build

Needs Visual Studio's MSBuild (the `dotnet` CLI cannot build VSIX projects). The VS SDK comes from NuGet,
so the "Visual Studio extension development" workload is not required.

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
    src\MuteComments\MuteComments.csproj -restore -p:Configuration=Release
```

Output: `src\MuteComments\bin\Release\net472\MuteComments.vsix`

## Install

The easiest way is from the Visual Studio Marketplace, which also keeps the extension up to date:

- In Visual Studio, open `Extensions > Manage Extensions`, search for **Mute Comments** and install it, or
- get it from the [Marketplace page](https://marketplace.visualstudio.com/items?itemName=Pozitron.MuteComments).

Restart Visual Studio when asked.

### From a local build

Close Visual Studio and double-click the `.vsix`. Installing a newer version over an older one upgrades it.

To try a build without touching your normal setup, install it into the experimental instance instead and
start that with `devenv /RootSuffix Exp`:

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe" `
    /rootSuffix:Exp src\MuteComments\bin\Release\net472\MuteComments.vsix
```

(Building with `-p:DeployExtension=true` also copies the extension there, but after a version change the
new copy is not enabled, so prefer the installer.)

## Testing

`tools\` holds the helpers used to check the extension by hand; `tools\samples\` has files full of awkward
cases (comment markers inside strings, interpolation holes, raw strings, `#region` names).

- `lexer-test.ps1 -File tools\samples\Tricky.cs` runs the scanner on a file and prints every region it would
  hide, with its tooltip text. Needs a Release build. Expect 21 regions for `Tricky.cs`, 10 for `Tricky.vb`.
- `launch.ps1 -File <path>` starts the experimental instance on a file and prints its process ID.
- `dte.ps1` (dot-source it, then `Get-Dte <pid>`) gives automation access to that one instance, e.g.
  `$dte.ExecuteCommand('Edit.ToggleAllCommentHiding')`.
- `capture-window.ps1` and `crop.ps1` take and crop a screenshot of that instance's window.
- `make-icon.ps1` regenerates `icon.png` and `preview.png` in the repository root.

## How it works

- `CommentScanner` is a small lexer that finds comments while skipping strings and character literals,
  so a `//` inside a string is left alone.
- `CommentTagger` publishes an outlining region for each comment of a kind that is switched on.
- `CommentCollapser` keeps those regions collapsed in each editor view, except the one the caret is in
  and any you expanded by hand.
- `CommentFormatter` produces the tooltip text.
- `MuteCommentsPackage` hosts the toggle commands; `MuteCommentsSettings` persists the switches.
