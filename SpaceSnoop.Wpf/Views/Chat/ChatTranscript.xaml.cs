using System.Collections.Specialized;

namespace SpaceSnoop.Wpf.Views.Chat;

public partial class ChatTranscript : UserControl
{
    private bool _stickToBottom = true;
    private int _messageCount;
    private double _lastHeight;

    public ChatTranscript()
    {
        InitializeComponent();
        ((INotifyCollectionChanged)Conversation.Items).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                _stickToBottom = true;
                _messageCount = 0;
            }
        };
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer scroll || !ReferenceEquals(scroll.TemplatedParent, sender))
        {
            return;
        }

        var count = Conversation.Items.Count;
        var height = count > 0 && Conversation.ItemContainerGenerator.ContainerFromIndex(count - 1) is FrameworkElement last
            ? last.ActualHeight
            : 0;

        var changed = count != _messageCount || (height > 0 && Math.Abs(height - _lastHeight) > 0.01);
        _messageCount = count;
        _lastHeight = height;

        var gap = scroll.ScrollableHeight - scroll.VerticalOffset;
        if (_stickToBottom && (changed || e.ViewportHeightChange != 0) && gap > 0.01)
        {
            scroll.ScrollToEnd();
            return;
        }

        _stickToBottom = gap < 4;
    }
}
