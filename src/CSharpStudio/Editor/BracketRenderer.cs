using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace CSharpStudio.Editor;

/// <summary>Highlights a matched bracket pair.</summary>
public sealed class BracketRenderer : IBackgroundRenderer
{
    IBrush _fill = new SolidColorBrush(Color.FromArgb(0x50, 0xE3, 0xA8, 0x57));
    IPen _border = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0xE3, 0xA8, 0x57)), 1);

    public (int Bracket, int Match)? Pair { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void SetColor(Color accent)
    {
        _fill = new SolidColorBrush(Color.FromArgb(0x50, accent.R, accent.G, accent.B));
        _border = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, accent.R, accent.G, accent.B)), 1);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Pair is not { } pair || !textView.VisualLinesValid) return;
        foreach (var offset in new[] { pair.Bracket, pair.Match })
        {
            var segment = new TextSegment { StartOffset = offset, Length = 1 };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                drawingContext.DrawRectangle(_fill, _border, rect);
        }
    }
}
