using System.Runtime.CompilerServices;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;

namespace WawiCallPro.Plugin.Windows;

/// <summary>Shows one wait indicator per control while its UI operations are running.</summary>
public static class LoadingIndicator
{
    private static readonly ConditionalWeakTable<Control, Indicator> Indicators = new();

    /// <summary>Open and dispose the scope on the control's UI thread.</summary>
    public static IDisposable? Show(Control owner, bool preferGridPanel = true)
    {
        if (owner.Disposing || owner.IsDisposed) return null;
        var indicator = Indicators.GetValue(owner, control => new Indicator(control, preferGridPanel));
        try { indicator.Enter(); }
        catch
        {
            indicator.Leave();
            throw;
        }
        return new Scope(indicator);
    }

    private sealed class Scope(Indicator indicator) : IDisposable
    {
        private Indicator? _indicator = indicator;

        public void Dispose()
        {
            var current = _indicator;
            _indicator = null;
            current?.Leave();
        }
    }

    private sealed class Indicator(Control owner, bool preferGridPanel)
    {
        private int _operations;
        private GridView? _view;
        private IOverlaySplashScreenHandle? _overlay;

        public void Enter()
        {
            if (++_operations != 1) return;
            owner.VisibleChanged += Update;
            owner.HandleCreated += Update;
            owner.HandleDestroyed += Hide;
            Update(owner, EventArgs.Empty);
        }

        public void Leave()
        {
            if (--_operations != 0) return;
            owner.VisibleChanged -= Update;
            owner.HandleCreated -= Update;
            owner.HandleDestroyed -= Hide;
            Indicators.Remove(owner);
            Hide(owner, EventArgs.Empty);
        }

        private void Update(object? sender, EventArgs e)
        {
            if (!owner.Visible || !owner.IsHandleCreated || owner.Disposing || owner.IsDisposed)
            {
                Hide(sender, e);
                return;
            }
            if (_view is not null || _overlay is not null) return;
            if (preferGridPanel && owner is GridControl { MainView: GridView view })
            {
                if (view.LoadingPanelVisible) return;
                _view = view;
                view.ShowLoadingPanel();
            }
            else if (owner.FindForm() is { Opacity: > 0, WindowState: not FormWindowState.Minimized })
            {
                _overlay = SplashScreenManager.ShowOverlayForm(owner,
                    new OverlayWindowOptions { StartupDelay = 150, DisableInput = false });
            }
        }

        private void Hide(object? sender, EventArgs e)
        {
            var view = _view;
            var overlay = _overlay;
            _view = null;
            _overlay = null;
            if (owner.IsHandleCreated && !owner.Disposing && !owner.IsDisposed) view?.HideLoadingPanel();
            overlay?.Dispose();
        }
    }
}
