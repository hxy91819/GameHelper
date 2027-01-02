using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace GameHelper.Desktop;

/// <summary>Spine lettering: Chinese characters stand upright and stack, Latin words turn clockwise, columns run right to left.</summary>
internal static class VerticalTitle
{
    internal sealed record Token(string Text, bool Upright);
    internal sealed record Column(IReadOnlyList<Token> Tokens, bool Trimmed);

    /// <summary>Splits a title into upright characters and rotated words; a word keeps its trailing space.</summary>
    internal static IReadOnlyList<Token> Tokenize(string title)
    {
        var tokens = new List<Token>();
        var word = "";
        void Flush() { if (word.Length > 0) tokens.Add(new(word, false)); word = ""; }
        var iterator = StringInfo.GetTextElementEnumerator(title);
        while (iterator.MoveNext())
        {
            var element = iterator.GetTextElement();
            if (IsUpright(element)) { Flush(); tokens.Add(new(element, true)); }
            else { word += element; if (char.IsWhiteSpace(element[0])) Flush(); }
        }
        Flush();
        return tokens;
    }

    private static bool IsUpright(string element)
    {
        var rune = element.EnumerateRunes().First().Value;
        return rune is >= 0x2E80 and <= 0x9FFF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0xFF01 and <= 0xFF60 or >= 0x1F000;
    }

    /// <summary>Greedy column filling; the last permitted column keeps the token that no longer fits, to be drawn with an ellipsis.</summary>
    internal static IReadOnlyList<Column> Layout(IReadOnlyList<Token> tokens, Func<Token, double> length, double available, int maximumColumns)
    {
        var columns = new List<Column>();
        var current = new List<Token>();
        double used = 0;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index]; var size = length(token);
            if (used + size > available + .5 && current.Count > 0)
            {
                if (columns.Count + 1 >= maximumColumns) { current.Add(token); columns.Add(new(current, true)); return columns; }
                columns.Add(new(current, false)); current = []; used = 0;
            }
            current.Add(token); used += size;
        }
        if (current.Count > 0) columns.Add(new(current, used > available + .5));
        return columns;
    }

    private static readonly Typeface Face = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static FormattedText Letter(string value, double size, Brush brush, double pixelsPerDip) =>
        new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush, pixelsPerDip);
    private static double LengthOf(Token token, double size, double pixelsPerDip) =>
        token.Upright ? size * 1.12 : Letter(token.Text, size, Brushes.White, pixelsPerDip).WidthIncludingTrailingWhitespace;
    private static IReadOnlyList<Column> Arrange(string title, Size room, double size, double pixelsPerDip, bool wrap) =>
        Layout(Tokenize(title.Trim()), token => LengthOf(token, size, pixelsPerDip), room.Height, wrap ? Math.Clamp((int)(room.Width / (size * 1.28)), 1, 3) : 1);

    /// <summary>Height the lettering really uses inside <paramref name="room"/>, so the rest can show the cover.</summary>
    internal static double Measure(string title, Size room, double size, double pixelsPerDip, bool wrap) =>
        Arrange(title, room, size, pixelsPerDip, wrap).Select(column => column.Trimmed ? room.Height
            : Math.Min(room.Height, column.Tokens.Sum(token => LengthOf(token, size, pixelsPerDip)))).DefaultIfEmpty(0).Max();

    internal static void Draw(DrawingContext dc, string title, Rect bounds, double size, Brush brush, double pixelsPerDip, bool wrap)
    {
        if (bounds.Width < 6 || bounds.Height < size) return;
        FormattedText Text(string value) => Letter(value, size, brush, pixelsPerDip);
        var line = size * 1.28;
        double Length(Token token) => LengthOf(token, size, pixelsPerDip);
        var columns = Arrange(title, bounds.Size, size, pixelsPerDip, wrap);
        var x = bounds.Left + (bounds.Width + columns.Count * line) / 2 - line;
        dc.PushClip(new RectangleGeometry(bounds));
        foreach (var column in columns)
        {
            var y = bounds.Top;
            foreach (var token in column.Tokens)
            {
                var text = Text(token.Text);
                var length = Length(token);
                var room = bounds.Bottom - y;
                if (token.Upright && length > room + .5)
                {
                    // Three stacked dots: the vertical form of an ellipsis.
                    for (var dot = 0; dot < 3 && room > 6; dot++) dc.DrawEllipse(brush, null, new Point(x + line / 2, y + 2 + dot * 4), .9, .9);
                    break;
                }
                if (!token.Upright && length > room + .5 && room < size * 1.5) break;
                if (token.Upright) dc.DrawText(text, new Point(x + (line - text.Width) / 2, y + (length - text.Height) / 2));
                else
                {
                    if (y + length > bounds.Bottom + .5) { text.MaxTextWidth = Math.Max(size, bounds.Bottom - y); text.MaxLineCount = 1; text.Trimming = TextTrimming.CharacterEllipsis; }
                    dc.PushTransform(new MatrixTransform(0, 1, -1, 0, x + (line + text.Height) / 2, y));
                    dc.DrawText(text, new Point());
                    dc.Pop();
                }
                y += length;
            }
            x -= line;
        }
        dc.Pop();
    }
}
