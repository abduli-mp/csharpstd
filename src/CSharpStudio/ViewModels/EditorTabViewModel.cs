using AvaloniaEdit.Document;

namespace CSharpStudio.ViewModels;

/// <summary>One open file. The document (with its undo stack) lives as long as the tab does.</summary>
public sealed class EditorTabViewModel : ObservableObject
{
    bool _isDirty;
    string _filePath;

    public EditorTabViewModel(string filePath, string text)
    {
        _filePath = filePath;
        Document = new TextDocument(text);
        Document.TextChanged += (_, _) => IsDirty = true;
    }

    public TextDocument Document { get; }

    public string FilePath
    {
        get => _filePath;
        private set
        {
            if (Set(ref _filePath, value)) Raise(nameof(Title));
        }
    }

    public string Title => Path.GetFileName(_filePath);

    public bool IsDirty
    {
        get => _isDirty;
        private set => Set(ref _isDirty, value);
    }

    public bool IsCSharp => _filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    public void MarkClean() => IsDirty = false;
}
