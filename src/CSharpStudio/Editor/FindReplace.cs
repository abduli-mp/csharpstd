using AvaloniaEdit;

namespace CSharpStudio.Editor;

/// <summary>Plain-text find / replace over the current editor document.</summary>
public sealed class FindReplace
{
    readonly TextEditor _editor;

    public FindReplace(TextEditor editor) => _editor = editor;

    public bool MatchCase { get; set; }

    StringComparison Comparison => MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public bool FindNext(string term, bool forward)
    {
        var doc = _editor.Document;
        if (doc == null || string.IsNullOrEmpty(term)) return false;
        var text = doc.Text;

        int index;
        if (forward)
        {
            var from = Math.Min(_editor.SelectionStart + _editor.SelectionLength, text.Length);
            index = text.IndexOf(term, from, Comparison);
            if (index < 0) index = text.IndexOf(term, 0, Comparison);
        }
        else
        {
            var searchStart = _editor.SelectionStart + term.Length - 2;
            index = searchStart >= 0 ? text.LastIndexOf(term, Math.Min(searchStart, text.Length - 1), Comparison) : -1;
            if (index < 0 && text.Length > 0) index = text.LastIndexOf(term, text.Length - 1, Comparison);
        }

        if (index < 0) return false;
        Select(index, term.Length);
        return true;
    }

    public bool ReplaceCurrent(string term, string replacement)
    {
        if (string.IsNullOrEmpty(term) || _editor.Document == null) return false;
        var selected = _editor.Document.GetText(_editor.SelectionStart, _editor.SelectionLength);
        if (string.Equals(selected, term, Comparison))
            _editor.Document.Replace(_editor.SelectionStart, _editor.SelectionLength, replacement);
        return FindNext(term, forward: true);
    }

    public int ReplaceAll(string term, string replacement)
    {
        var doc = _editor.Document;
        if (doc == null || string.IsNullOrEmpty(term)) return 0;

        var text = doc.Text;
        var hits = new List<int>();
        for (var i = text.IndexOf(term, 0, Comparison); i >= 0; i = text.IndexOf(term, i + term.Length, Comparison))
            hits.Add(i);
        if (hits.Count == 0) return 0;

        using (doc.RunUpdate())
        {
            for (var k = hits.Count - 1; k >= 0; k--)
                doc.Replace(hits[k], term.Length, replacement);
        }
        return hits.Count;
    }

    void Select(int start, int length)
    {
        _editor.Select(start, length);
        var line = _editor.Document.GetLineByOffset(start).LineNumber;
        _editor.ScrollToLine(line);
        _editor.TextArea.Caret.BringCaretToView();
    }
}
