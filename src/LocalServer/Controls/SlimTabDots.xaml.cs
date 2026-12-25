using System.Windows;
using System.Windows.Media.Animation;

namespace LocalServer.Controls;

public partial class SlimTabDots : System.Windows.Controls.UserControl
{
    private readonly Storyboard? _sb;

    public SlimTabDots()
    {
        InitializeComponent();
        _sb = TryFindResource("BounceStoryboard") as Storyboard;
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_sb == null) return;
        if (IsVisible)
            _sb.Begin(this, true);
        else
            _sb.Stop(this);
    }
}
