namespace SpaceSnoop.Wpf.ViewModels;

internal sealed class SelectionNotifications(Action notify)
{
    private int _depth;
    private bool _pending;

    public void Changed()
    {
        if (_depth == 0)
        {
            notify();
        }
        else
        {
            _pending = true;
        }
    }

    public void Apply<T>(IEnumerable<T> rows, Action<T> change)
    {
        _depth++;

        try
        {
            foreach (var row in rows)
            {
                change(row);
            }
        }
        finally
        {
            _depth--;

            if (_depth == 0 && _pending)
            {
                _pending = false;
                notify();
            }
        }
    }
}
