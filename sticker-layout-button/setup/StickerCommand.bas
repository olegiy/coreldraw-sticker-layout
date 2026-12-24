Option Explicit

Public Sub RunLayout()
    On Error GoTo Failed
    Dim executable As String
    executable = Environ$("LOCALAPPDATA") & "\OpenBot\CorelStickerLayout\StickerLayout.exe"
    If Len(Dir$(executable)) = 0 Then
        MsgBox "Не найдена программа раскладки.", vbExclamation, "Раскладка наклеек"
        Exit Sub
    End If
    Shell Chr$(34) & executable & Chr$(34) & " --window " & CStr(Application.AppWindow.Handle), vbNormalFocus
    Exit Sub
Failed:
    MsgBox "Не удалось запустить раскладку: " & Err.Description, vbExclamation, "Раскладка наклеек"
End Sub

Public Function CheckInstall() As String
    CheckInstall = "StickerLayout/1"
End Function
