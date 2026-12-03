using DevExpress.XtraBars.Docking2010;

namespace WawiCallPro.App.Views;

/// <summary>Sizes the wrapped rows of the DevExpress business navigation and enables keyboard selection.</summary>
public sealed class CallBusinessButtonPanel : WindowsUIButtonPanel
{
    public CallBusinessButtonPanel()
    {
        SetStyle(ControlStyles.Selectable, true);
    }

    internal int GetRequiredHeight()
    {
        if (Buttons.Count == 0) return 0;

        using var boldFont = new Font(Font, Font.Style | FontStyle.Bold);
        using var graphics = CreateGraphics();
        var gap = LogicalToDeviceUnits(ButtonInterval);
        var rows = 1;
        var usedWidth = 0;
        var rowHeight = 0;
        foreach (var button in Buttons.OfType<WindowsUIButton>())
        {
            var font = button.Checked ? boldFont : Font;
            if (!Equals(button.Appearance.Font, Font)) button.Appearance.Font = Font;
            button.Appearance.Options.UseFont = true;
            var text = TextRenderer.MeasureText(graphics, button.Caption, font);
            rowHeight = Math.Max(rowHeight, text.Height);
            if (WrapButtons && ClientSize.Width > 0 && usedWidth > 0 && usedWidth + gap + text.Width > ClientSize.Width)
            {
                rows++;
                usedWidth = 0;
            }
            usedWidth += (usedWidth == 0 ? 0 : gap) + text.Width;
        }
        return rows * rowHeight + (rows - 1) * gap + LogicalToDeviceUnits(2);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Modifiers != Keys.None || Buttons.Count == 0) return;
        var buttons = Buttons.OfType<WindowsUIButton>().ToArray();
        var current = Array.FindIndex(buttons, button => button.Checked);
        var next = e.KeyCode switch
        {
            Keys.Home => 0,
            Keys.End => buttons.Length - 1,
            Keys.Left or Keys.Up => (current <= 0 ? buttons.Length : current) - 1,
            Keys.Right or Keys.Down => (current + 1) % buttons.Length,
            _ => -1
        };
        if (next < 0) return;
        buttons[next].Checked = true;
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && CanFocus) Focus();
        base.OnMouseDown(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }
}
