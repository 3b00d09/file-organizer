using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace FileOrganizer.App.Views;

public partial class ResultsView : UserControl
{
    private Vector _before;
    private bool _searching;

    public ResultsView()
    {
        InitializeComponent();
        SearchBox.TextChanging += (_, _) => KeepPlace();
    }

    // What was found is shown from the top. Clearing the search goes back to where the list was.
    private void KeepPlace()
    {
        var searching = !string.IsNullOrWhiteSpace(SearchBox.Text);
        if (searching && !_searching) _before = List.Offset;
        if (searching || _searching)
        {
            UpdateLayout();
            List.Offset = searching ? default : _before;
        }
        _searching = searching;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !SearchBox.IsEffectivelyVisible) return;
        if (e is { Key: Key.F, KeyModifiers: KeyModifiers.Control })
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsFocused)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }
}
