namespace SpaceSnoop.Wpf.Views;

public partial class ChatView : UserControl, IView<ChatViewModel>
{
    public ChatView()
    {
        InitializeComponent();

        Loaded += async (_, _) =>
        {
            if (DataContext is ChatViewModel vm)
            {
                await vm.EnsureLoadedAsync();
            }
        };
    }

    private void OnReadingAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // With a conversation open, even a long access notice must leave the messages reachable.
        BannerRow.MaxHeight = e.NewSize.Height / 2;
    }
}
