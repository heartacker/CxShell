using Avalonia.Controls;

namespace CxShell.Views;

/// <summary>
/// Non-interactive monitoring overlay for RDP sessions: a dim mask plus a
/// stats card (frame rate, transport rates, codec, latency, resolution)
/// driven by <see cref="ViewModels.RdpViewModel.IsMonitorOverlayVisible"/>.
/// Placed over the remote desktop viewport in <see cref="RdpView"/> and
/// <see cref="RdpMonitorWindow"/>; it never takes pointer input.
/// </summary>
public partial class RdpStatsOverlay : UserControl
{
    public RdpStatsOverlay()
    {
        InitializeComponent();
    }
}
