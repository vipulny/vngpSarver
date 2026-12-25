using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace LocalServer.Controls;

public partial class ThreeDotLoader : System.Windows.Controls.UserControl
{
    private Storyboard? _storyboard;

    public ThreeDotLoader()
    {
        InitializeComponent();
        _storyboard = Resources["DotOrbitStoryboard"] as Storyboard;
        Loaded += (_, _) => UpdateAnimationState();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateAnimationState();
    }

    private void UpdateAnimationState()
    {
        if (_storyboard == null) return;
        if (IsVisible)
            _storyboard.Begin(this, true);
        else
            _storyboard.Stop(this);
    }
}
