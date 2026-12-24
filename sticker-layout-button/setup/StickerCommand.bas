Option Explicit

Public Sub RunLayout()
    On Error GoTo Failed
    Dim executable As String
    Dim english As Boolean
    english = EnglishDialogs()
    executable = Environ$("LOCALAPPDATA") & "\OpenBot\CorelStickerLayout\StickerLayout.exe"
    If Len(Dir$(executable)) = 0 Then
        MsgBox DialogText(english, "Не найдена программа раскладки. Повторите установку.", _
            "Sticker Layout was not found. Run the installer again."), vbExclamation, _
            DialogText(english, "Раскладка наклеек", "Sticker Layout")
        Exit Sub
    End If
    Shell Chr$(34) & executable & Chr$(34) & " --window " & CStr(Application.AppWindow.Handle), vbNormalFocus
    Exit Sub
Failed:
    Dim errorNumber As Long
    errorNumber = Err.Number
    MsgBox DialogText(english, "Не удалось запустить раскладку. Код ошибки ", _
        "Could not start Sticker Layout. Error ") & CStr(errorNumber), vbExclamation, _
        DialogText(english, "Раскладка наклеек", "Sticker Layout")
End Sub

Private Function EnglishDialogs() As Boolean
    On Error GoTo Done
    Dim handle As Integer
    Dim preference As String
    handle = FreeFile
    Open Environ$("LOCALAPPDATA") & "\OpenBot\StickerSettings.language" For Input As #handle
    Line Input #handle, preference
    EnglishDialogs = (LCase$(Trim$(preference)) = "en")
Done:
    On Error Resume Next
    If handle > 0 Then Close #handle
End Function

Private Function DialogText(ByVal english As Boolean, ByVal russian As String, ByVal translated As String) As String
    If english Then
        DialogText = translated
    Else
        DialogText = russian
    End If
End Function

Public Function CheckInstall() As String
    CheckInstall = "StickerLayout/2"
End Function
