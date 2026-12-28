using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FileOrganizer.App.ViewModels;

namespace FileOrganizer.App.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        DragDrop.AddDragEnterHandler(this, DraggedOver);
        DragDrop.AddDragOverHandler(this, DraggedOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropHint.IsVisible = false);
        DragDrop.AddDropHandler(this, Dropped);
        // Rows that come into view, such as with the Tab key, must not end up behind the pinned headings.
        FolderList.AddHandler(RequestBringIntoViewEvent, (_, e) => e.TargetRect = e.TargetRect.Inflate(new Thickness(0, 40, 0, 0)));
        // Rows are made in the order they come into view, so the Tab key has to be told which one is next.
        KeyboardNavigation.SetTabNavigation(FolderList, KeyboardNavigationMode.Local);
        FolderList.ContainerPrepared += (_, e) =>
        {
            KeyboardNavigation.SetTabNavigation(e.Container, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(e.Container, e.Index);
        };
        FolderList.ContainerIndexChanged += (_, e) => KeyboardNavigation.SetTabIndex(e.Container, e.NewIndex);
    }

    // It never accepts a move, since the program the folder is dragged from might then delete it.
    private void DraggedOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects &= !files ? DragDropEffects.None : e.DragEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.Copy;
        DropHint.IsVisible = files;
        e.Handled = true;
    }

    private void Dropped(object? sender, DragEventArgs e)
    {
        DraggedOver(sender, e);
        DropHint.IsVisible = false;
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        (DataContext as HomeViewModel)?.Drop(paths);
        Scroller.Offset = default; // where the new folder shows, or why it can't be used
    }

    private void Scrolled(object? sender, ScrollChangedEventArgs e) =>
        PinnedHeadings.IsVisible = Headings.IsEffectivelyVisible && Headings.TranslatePoint(default, Scroller) is { Y: < 0 };

    // The button that was clicked goes away, because its folder is the chosen one now.
    private void PlaceClicked(object? sender, RoutedEventArgs e)
    {
        this.MoveFocus("ChangeButton");
        this.MoveFocus("OtherButton");
    }

    // The button that had the keyboard is hidden while the question is shown, so the keyboard moves along, and back again.
    private void QuestionChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && e.NewValue is true) this.MoveFocus("CancelButton");
    }

    private void CancelClicked(object? sender, RoutedEventArgs e) => this.MoveFocus("PreviewButton");
}
