using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Parties;

namespace WawiCallPro.Plugin.Windows;

internal sealed partial class PartyBusinessPage : XtraUserControl
{
    public PartyBusinessPage() => InitializeComponent();

    internal PartyBusinessPage(PluginViewDescriptor descriptor, PartyKey party) : this()
    {
        Party = party;
        (masterLabel.Text, detailLabel.Text) = descriptor.Id switch
        {
            PartyBusinessViews.Orders => ("Aufträge", "Artikel zum Auftrag"),
            PartyBusinessViews.TopItems => ("Top-Artikel", "Aufträge zum Artikel"),
            _ => ("", "")
        };
        masterLabel.Visible = masterLabel.Text.Length > 0;
        detailLabel.Visible = detailLabel.Text.Length > 0;
    }

    internal PartyKey? Party { get; }
}
