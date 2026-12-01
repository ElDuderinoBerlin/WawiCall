using DevExpress.Utils;

namespace WawiCallPro.App.Hosting;

/// <summary>Applies the tooltip preference on the UI thread, including controllers with custom hint content.</summary>
internal static class AppToolTips
{
    [ThreadStatic] private static HashSet<ToolTipController>? _customControllers;

    public static void Register(ToolTipController controller)
    {
        if (!(_customControllers ??= []).Add(controller)) return;

        controller.ToolTipType = ToolTipType.SuperTip;
        controller.Disposed += RemoveController;
        Update(controller, ToolTipController.DefaultController.Active);
    }

    public static void SetEnabled(bool enabled)
    {
        Update(ToolTipController.DefaultController, enabled);
        if (_customControllers is null) return;

        foreach (var controller in _customControllers)
            Update(controller, enabled);
    }

    private static void RemoveController(object? sender, EventArgs e)
    {
        if (sender is ToolTipController controller)
            _customControllers?.Remove(controller);
    }

    private static void Update(ToolTipController controller, bool enabled)
    {
        controller.Active = enabled;
        if (!enabled) controller.HideHint();
    }
}
