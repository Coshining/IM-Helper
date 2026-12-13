using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace System.Windows.Forms
{
    internal enum ComboBoxStyle { DropDownList }
    internal enum ScrollBars { Vertical }
    internal enum DateTimePickerFormat { Custom }
    internal class Label : Control { internal string Text { get; set; } }
    internal class CheckBox : Control { internal bool Checked { get; set; } }
    internal class TextBox : Label
    {
        internal int Width, Height;
        internal bool Multiline, ReadOnly;
        internal ScrollBars ScrollBars;
        internal void Clear() { Text = ""; }
        internal void ClearUndo() { }
    }
    internal class ListBox : Control
    {
        internal int Width, Height;
        internal bool HorizontalScrollbar;
        internal readonly List<object> Items = new List<object>();
        internal int SelectedIndex { get; set; }
        internal object SelectedItem { get; set; }
        internal event EventHandler SelectedIndexChanged { add { } remove { } }
    }
    internal sealed class ComboBox : ListBox { internal ComboBoxStyle DropDownStyle; }
    internal sealed class DateTimePicker : Control
    {
        internal DateTimePickerFormat Format;
        internal string CustomFormat;
        internal int Width;
        internal DateTime Value;
    }
    internal static class Clipboard
    {
        internal static readonly List<string> Writes = new List<string>();
        internal static void SetText(string value) { Writes.Add(value); }
    }
}

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        sealed class Container { internal readonly List<Control> Controls = new List<Control>(); }
        readonly Dictionary<string, Action> commands = new Dictionary<string, Action>();
        readonly ListBox tabs = new ListBox();
        readonly TextBox excluded = new TextBox();
        readonly Label state = new Label();
        readonly Book book;
        readonly string contact = "私聊哨兵";
        readonly bool group = false, synthetic = false;
        DateTime due;
        static CheckBox Toggle(string name, bool value) { return new CheckBox { Checked = value }; }
        static Label Caption(string text) { return new Label { Text = text }; }
        static Container Page(string name) { return new Container(); }
        static void Row(Container page, params Control[] controls) { }
        Control Command(string name, Action command) { commands.Add(name, command); return new Control(); }
        void Save() { throw new InvalidOperationException(); }
        void Tick() { throw new InvalidOperationException(due.ToString()); }
        void Cancel() { throw new InvalidOperationException(); }
        void Status() { throw new InvalidOperationException(); }
        bool Confirm(string message) { throw new InvalidOperationException(); }

        internal MomentsPanel(Book data) { book = data; BuildList(); }
        internal void Select(Post post) { SelectPost(post); }
        internal void Press(string command) { commands[command](); }
        internal TextBox Comment { get { return comment; } }
        internal string Details { get { return detail.Text; } }
        internal string DraftText { get { return draft.Text; } }
    }
}
