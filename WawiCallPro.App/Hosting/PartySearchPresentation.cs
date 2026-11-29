using DevExpress.XtraEditors;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraTab;
using WawiCallPro.Plugin.Windows;

namespace WawiCallPro.App.Hosting;

internal sealed class PartySearchPresentation(AppUiState state) : IPartySearchPresentation
{
    private const string GridLayoutKey = "PartySearch-v1";

    public void SizeButtons(params SimpleButton[] buttons) => UiButtonSizing.Apply(buttons);
    public void Restore(GridView view) => state.Restore(view, GridLayoutKey);
    public void Save(GridView view) => state.Save(view, GridLayoutKey);
    public void AttachTabs(XtraTabControl tabs) => state.AttachTabs(tabs, "PartySearch");
}
