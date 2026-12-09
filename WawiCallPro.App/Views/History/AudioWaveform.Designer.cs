namespace WawiCallPro.App.Views;

partial class AudioWaveform
{
    protected override void Dispose(bool disposing)
    {
        if (disposing) _outline?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        SuspendLayout();
        AccessibleName = "Pegelverlauf der Aufnahme";
        AccessibleRole = System.Windows.Forms.AccessibleRole.Graphic;
        Name = "AudioWaveform";
        Size = new System.Drawing.Size(320, 28);
        TabStop = false;
        ResumeLayout(false);
    }
}
