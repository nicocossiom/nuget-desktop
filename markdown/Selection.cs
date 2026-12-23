using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Controls.Documents;
using System.Text;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NuGetDesktop.Markdown;

public sealed partial class MarkdownView
{
    class DocumentText : SelectableTextBlock
    {
        // A hosted link occupies one layout position, even when its caption spans several words.
        public int Length
        {
            get
            {
                int total = 0;
                var lines = TextLayout.TextLines;
                for (int i = 0; i < lines.Count; i++) total += lines[i].Length;
                return total;
            }
        }

        public string CopySelection()
        {
            if (Inlines is not { Count: > 0 }) return SelectedText;
            int start = Math.Min(SelectionStart, SelectionEnd), end = Math.Max(SelectionStart, SelectionEnd);
            if (start == end) return "";
            var result = new StringBuilder();
            int offset = 0;
            void Append(InlineCollection items)
            {
                foreach (var item in items)
                {
                    if (offset >= end) break;
                    if (item is Span span) Append(span.Inlines);
                    else if (item is Run { Text: { } value })
                    {
                        var first = Math.Max(start - offset, 0);
                        var last = Math.Min(end - offset, value.Length);
                        if (last > first) result.Append(value, first, last - first);
                        offset += value.Length;
                    }
                    else if (offset++ >= start && item is InlineUIContainer { Child: HyperlinkButton { Content: TextBlock label } })
                        result.Append(label.Text);
                }
            }
            Append(Inlines);
            return result.ToString();
        }

        protected override void RenderTextLayout(DrawingContext context, Point origin)
        {
            if (SelectionBrush == null || SelectionStart == SelectionEnd)
            {
                base.RenderTextLayout(context, origin);
                return;
            }
            // Round inward so adjacent lines never paint the same translucent pixels.
            var start = Math.Min(SelectionStart, SelectionEnd);
            foreach (var rect in TextLayout.HitTestTextRange(start, Math.Abs(SelectionEnd - SelectionStart)))
            {
                var top = Math.Ceiling(rect.Top + origin.Y) + 1;
                var bottom = Math.Floor(rect.Bottom + origin.Y) - 1;
                if (bottom > top)
                    context.FillRectangle(SelectionBrush, new Rect(rect.Left + origin.X, top, rect.Width, bottom - top));
            }
            TextLayout.Draw(context, origin);
        }
    }

    void EnableSelection(Action<string> copy)
    {
        DocumentText[] blocks = [];
        int anchor = -1, start = 0;
        bool spanning = false;

        void Clear()
        {
            if (spanning) foreach (var block in blocks) block.SelectionStart = block.SelectionEnd = 0;
            blocks = [];
            anchor = -1;
            spanning = false;
        }

        static int Hit(DocumentText block, Point point) =>
            point.Y < 0 ? 0 : point.Y >= block.Bounds.Height ? block.Length :
                Math.Clamp(block.TextLayout.HitTestPoint(point).TextPosition, 0, block.Length);

        static int Nearest(DocumentText[] blocks, PointerEventArgs e)
        {
            var target = 0;
            double distance = double.MaxValue;
            for (int i = 0; i < blocks.Length; i++)
            {
                var point = e.GetPosition(blocks[i]);
                var bounds = blocks[i].Bounds;
                var delta = Math.Abs(point.Y - Math.Clamp(point.Y, 0, bounds.Height)) +
                    Math.Abs(point.X - Math.Clamp(point.X, 0, bounds.Width));
                if (delta < distance) (target, distance) = (i, delta);
            }
            return target;
        }

        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            Clear();
            if (e.ClickCount != 1 || e.Source is not Visual source ||
                source.GetSelfAndVisualAncestors().TakeWhile(v => v != this).Any(v => v is Button or ScrollBar or VideoViewer)) return;
            var candidates = this.GetVisualDescendants().OfType<DocumentText>().Where(b => b.IsEffectivelyVisible).ToArray();
            if (candidates.Length == 0) return;
            int index = Nearest(candidates, e);
            var first = candidates[index];
            first.Focus();
            blocks = candidates;
            anchor = index;
            start = Hit(first, e.GetPosition(first));
            if (source is not DocumentText)
            {
                first.SelectionStart = first.SelectionEnd = start;
                spanning = true;
                e.Pointer.Capture(this);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (anchor < 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            int target = Nearest(blocks, e);
            if (!spanning && target == anchor) return;
            spanning = true;
            var end = Hit(blocks[target], e.GetPosition(blocks[target]));
            var (low, high, from, to) = target < anchor ? (target, anchor, end, start) : (anchor, target, start, end);
            for (int i = 0; i < blocks.Length; i++)
            {
                var block = blocks[i];
                int nextStart = i == low ? from : 0;
                int nextEnd = i == high ? to : i >= low && i < high ? block.Length : 0;
                if (block.SelectionStart != nextStart) block.SelectionStart = nextStart;
                if (block.SelectionEnd != nextEnd) block.SelectionEnd = nextEnd;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            anchor = -1;
            if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!spanning || e.Key != Key.C || !e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
            copy(string.Join(Environment.NewLine, blocks.Select(b => b.CopySelection()).Where(s => s.Length > 0)));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        LostFocus += (_, e) => { if (e.Source is DocumentText) Clear(); };
        DetachedFromVisualTree += (_, _) => Clear();
    }
}
