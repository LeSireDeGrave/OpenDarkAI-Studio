using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Studio;

internal sealed partial class StudioWindow
{
    private static readonly Regex MarkdownHeading = new(@"^ {0,3}(#{1,6})[ \t]+(.+)$");
    private static readonly Regex MarkdownList = new(@"^( {0,12})([-+*]|\d{1,9}[.)])[ \t]+(.+)$");
    private static readonly Regex MarkdownFence = new(@"^ {0,3}(`{3,}|~{3,})(.*)$");
    private static readonly Regex MarkdownEmphasis = new(
        @"(?<!\\)(?:(?<code>`[^`\r\n]+`)|(?<strong>\*\*(?=\S)[^*\r\n]+(?<=\S)\*\*|__(?=\S)[^_\r\n]+(?<=\S)__)|(?<italic>(?<![\w*])\*(?=\S)[^*\r\n]+(?<=\S)\*(?![\w*])|(?<![\w_])_(?=\S)[^_\r\n]+(?<=\S)_(?![\w_])))");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, monospace");

    private void RenderAnswer()
    {
        var text = answer.Text;
        // The text box remains the source for clipboard, conversation history and transformations.
        var rendered = original.Text is { Length: > 0 } || string.IsNullOrEmpty(text) ? null : RenderMarkdown(text);
        formattedAnswer.Content = rendered;
        formattedAnswer.IsVisible = rendered is not null;
        answer.IsVisible = rendered is null;
        if (rendered is not null) formattedAnswer.Offset = default;
    }

    private Control? RenderMarkdown(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = Vertical(8);
        blocks.Margin = new Thickness(5, 2, 12, 4);
        var formatted = false;
        var paragraph = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var fence = MarkdownFence.Match(line);
            if (fence.Success && !fence.Groups[2].Value.Contains(fence.Groups[1].Value[0]))
            {
                var marker = fence.Groups[1].Value;
                var end = index + 1;
                for (; end < lines.Length; end++)
                {
                    var closing = MarkdownFence.Match(lines[end]);
                    if (closing.Success && closing.Groups[1].Value[0] == marker[0] &&
                        closing.Groups[1].Length >= marker.Length && string.IsNullOrWhiteSpace(closing.Groups[2].Value))
                        break;
                }
                if (end < lines.Length)
                {
                    FlushParagraph();
                    var code = AnswerBlock(string.Join('\n', lines[(index + 1)..end]));
                    code.FontFamily = CodeFont;
                    blocks.Children.Add(new Border { Background = Canvas, CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(10), Child = code });
                    formatted = true;
                    index = end;
                    continue;
                }
                // Keep an incomplete fence and its remaining text readable without parsing its contents.
                paragraph.AddRange(lines[index..]);
                break;
            }
            if (string.IsNullOrWhiteSpace(line)) { FlushParagraph(); continue; }
            var heading = MarkdownHeading.Match(line);
            var item = MarkdownList.Match(line);
            if (heading.Success)
            {
                FlushParagraph();
                var title = InlineBlock(heading.Groups[2].Value);
                title.FontWeight = FontWeight.SemiBold;
                title.FontSize += Math.Max(2, 10 - heading.Groups[1].Length * 2);
                blocks.Children.Add(title);
                formatted = true;
            }
            else if (item.Success)
            {
                FlushParagraph();
                var marker = item.Groups[2].Value;
                var row = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8,
                    Margin = new Thickness(item.Groups[1].Length * 4 + 8, 0, 0, 0) };
                row.Children.Add(Label(marker.Length == 1 ? "•" : marker, appearance.ReadingSize, color: Muted));
                Put(row, InlineBlock(item.Groups[3].Value), 0, 1);
                blocks.Children.Add(row);
                formatted = true;
            }
            else paragraph.Add(line);
        }
        FlushParagraph();
        return formatted ? blocks : null;

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            blocks.Children.Add(InlineBlock(string.Join('\n', paragraph)));
            paragraph.Clear();
        }

        SelectableTextBlock InlineBlock(string value)
        {
            var block = AnswerBlock("");
            var position = 0;
            foreach (Match token in MarkdownEmphasis.Matches(value))
            {
                block.Inlines!.Add(new Run(value[position..token.Index]));
                var strong = token.Groups["strong"].Success;
                var trim = strong ? 2 : 1;
                var styled = new Run(token.Value[trim..^trim]);
                if (strong) styled.FontWeight = FontWeight.Bold;
                else if (token.Groups["code"].Success) styled.FontFamily = CodeFont;
                else styled.FontStyle = FontStyle.Italic;
                block.Inlines.Add(styled);
                position = token.Index + token.Length;
                formatted = true;
            }
            block.Inlines!.Add(new Run(value[position..]));
            return block;
        }
    }

    private SelectableTextBlock AnswerBlock(string text) => new()
    {
        Text = text, FontSize = appearance.ReadingSize, Foreground = Ink,
        TextWrapping = TextWrapping.Wrap, SelectionBrush = NightTheme.Brush("Selection")
    };
}
