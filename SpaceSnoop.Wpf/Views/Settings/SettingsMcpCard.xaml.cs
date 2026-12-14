namespace SpaceSnoop.Wpf.Views.Settings;

public partial class SettingsMcpCard : UserControl
{
    public SettingsMcpCard()
    {
        InitializeComponent();
    }

    private void OnTokenVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is false)
        {
            McpTokenEditor.IsRevealed = false;
        }
    }
}
