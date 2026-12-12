using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Microsoft.CodeAnalysis;

namespace CSharpStudio.Editor;

public sealed class DiagnosticSegment : TextSegment
{
    public DiagnosticSeverity Severity { get; init; }
    public string Id { get; init; } = "";
    public string Message { get; init; } = "";
}

/// <summary>Draws wavy underlines for diagnostics. Segments follow edits automatically.</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    IPen _errorPen = new Pen(Brushes.IndianRed, 1);
    IPen _warningPen = new Pen(Brushes.Goldenrod, 1);

    public TextSegmentCollection<DiagnosticSegment>? Segments { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void SetColors(Color error, Color warning)
    {
        _errorPen = new Pen(new SolidColorBrush(error), 1);
        _warningPen = new Pen(new SolidColorBrush(warning), 1);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var segments = Segments;
        if (segments == null || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;

        var viewStart = textView.VisualLines[0].FirstDocumentLine.Offset;
        var viewEnd = textView.VisualLines[^1].LastDocumentLine.EndOffset;

        foreach (var segment in segments.FindOverlappingSegments(viewStart, viewEnd - viewStart))
        {
            var pen = segment.Severity == DiagnosticSeverity.Error ? _errorPen : _warningPen;
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                DrawWave(drawingContext, pen, rect.BottomLeft, rect.BottomRight);
        }
    }

    static void DrawWave(DrawingContext dc, IPen pen, Point start, Point end)
    {
        if (end.X - start.X < 1) return;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            const double step = 2;
            var y = start.Y - 1;
            ctx.BeginFigure(new Point(start.X, y), false);
            var up = true;
            for (var x = start.X + step; x < end.X + step; x += step)
            {
                ctx.LineTo(new Point(Math.Min(x, end.X), up ? y - 2 : y));
                up = !up;
            }
            ctx.EndFigure(false);
        }
        dc.DrawGeometry(null, pen, geometry);
    }
}
