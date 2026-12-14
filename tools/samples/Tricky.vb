' Header one
' Header two
Imports System ' YES trailing

Namespace N
    ''' <summary>doc</summary>
    ''' <remarks>r</remarks>
    Public Class C
        Dim a As String = "it's NOT a comment"
        Dim b As String = "quote "" ' NOT" ' YES after string
        Dim c As Char = "'"c ' YES after char
        REM YES rem comment
        Dim theorem As Integer = 1 : REM YES rem after colon
        Dim remove = Remainder.Rem ' YES only this part
        '''' YES four apostrophes is a line comment
        Dim d = 1 ''' YES trailing triple is a line comment
    End Class
End Namespace
