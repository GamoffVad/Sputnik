#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Sputnik;

static partial class Checks
{
    static void CheckNoteModes(string data)
    {
        var folder = Directory.CreateDirectory(Path.Combine(data, "note-mode")).FullName;
        var notes = new StickyNotes(folder, Outside, () => { });
        var windows = Field<Dictionary<string,StickyNoteWindow>>(notes,"windows");
        void Verify(NoteMode mode, int shown)
        {
            Check(notes.Mode == mode && windows.Values.Count(w => w.IsVisible) == shown, $"Expected {mode} with {shown} visible");
            foreach (var note in notes.All)
                if (windows.TryGetValue(note.Id, out var window))
                    Check(window.Topmost == (note.Pinned || window.IsVisible && mode == NoteMode.AboveWindows),
                        "Group mode did not respect the individual pin");
        }
        try
        {
            Verify(NoteMode.Hidden,0);
            notes.Toggle();
            Verify(NoteMode.Visible,1);
            var first = notes.All[0].Id;
            var pinned = notes.CreateText("Закреплено");
            var pin = Find<Button>(windows[pinned]).Single(b => AutomationProperties.GetName(b) == "Закрепить поверх окон");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(NoteMode.Visible,2);
            notes.Toggle();
            Verify(NoteMode.AboveWindows,2);
            string third = notes.CreateText("Открыто поверх окон");
            Verify(NoteMode.AboveWindows,3);
            windows[first].Close();
            Verify(NoteMode.AboveWindows,2);
            notes.Toggle();
            Verify(NoteMode.Hidden,0);
            notes.Toggle();
            Verify(NoteMode.Visible,3);
            notes.Toggle();
            Verify(NoteMode.AboveWindows,3);
            notes.CloseWindows();
            Verify(NoteMode.Hidden,0);
            notes.OpenById(third);
            Verify(NoteMode.Visible,1);
            notes.Toggle();
            Verify(NoteMode.AboveWindows,1);
            notes.OpenById(pinned);
            Verify(NoteMode.AboveWindows,2);
            notes.Toggle();
            Verify(NoteMode.Hidden,0);
            notes.Toggle();
            Verify(NoteMode.Visible,3);
            Check(StickyNotes.Load(folder).Single(n => n.Pinned).Id == pinned, "Temporary mode changed saved pins");
            Console.WriteLine("PASS notes show > always on top > hide, reopen, individual pin, creation and closing in group mode");
        }
        finally { notes.CloseWindows(); }
    }
}
