using DevExpress.XtraEditors;

namespace WawiCallPro.App.Hosting;

internal static class UiButtonSizing
{
    internal static Size Apply(params SimpleButton[] buttons) => ToolbarButtonLayoutHelper.Apply(buttons);
    internal static void UseNativeHeight(SimpleButton button) => ToolbarButtonLayoutHelper.UseNativeHeight(button);
    internal static void ReserveCaption(SimpleButton button, string caption) => ToolbarButtonLayoutHelper.ReserveCaption(button, caption);
    internal static void Attach(Control owner) => ToolbarButtonLayoutHelper.Attach(owner);
    internal static void Attach(Control owner, bool useNativeHeight) => ToolbarButtonLayoutHelper.Attach(owner, useNativeHeight);
}
