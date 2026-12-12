using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Microsoft.CodeAnalysis.Completion;

namespace CSharpStudio.Language;

/// <summary>Adapts a Roslyn <see cref="CompletionItem"/> to AvaloniaEdit's completion window.</summary>
public sealed class RoslynCompletionData : ICompletionData
{
    readonly CompletionResult _result;
    readonly CompletionItem _item;
    object? _description;

    public RoslynCompletionData(CompletionResult result, CompletionItem item)
    {
        _result = result;
        _item = item;
        Content = BuildContent(item);
    }

    public IImage? Image => null;
    public string Text => _item.FilterText;
    public object Content { get; }
    public double Priority => 0;

    public object? Description => _description ??= LoadDescription();

    static object BuildContent(CompletionItem item)
    {
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = item.DisplayText });
        var kind = item.Tags.FirstOrDefault();
        if (!string.IsNullOrEmpty(kind))
            panel.Children.Add(new TextBlock { Text = kind, Opacity = 0.5, FontSize = 11, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        return panel;
    }

    object? LoadDescription()
    {
        try
        {
            var task = Task.Run(() => _result.Service.GetDescriptionAsync(_result.Document, _item));
            if (!task.Wait(400)) return null;
            var text = task.Result?.Text;
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        CompletionChange change;
        try
        {
            change = Task.Run(() => _result.Service.GetChangeAsync(_result.Document, _item)).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            textArea.Document.Replace(completionSegment, _item.DisplayText);
            return;
        }

        // The change was computed for the text at completion time; the user may have typed filter
        // characters since, so replace from the change start up to the current end of the typed word.
        var start = Math.Min(change.TextChange.Span.Start, textArea.Document.TextLength);
        var end = Math.Max(start, Math.Min(completionSegment.EndOffset, textArea.Document.TextLength));
        var newText = change.TextChange.NewText ?? "";

        textArea.Document.Replace(start, end - start, newText);
        var caret = change.NewPosition is int np ? np : start + newText.Length;
        textArea.Caret.Offset = Math.Clamp(caret, 0, textArea.Document.TextLength);
    }
}
