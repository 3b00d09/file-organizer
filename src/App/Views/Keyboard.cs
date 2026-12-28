using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FileOrganizer.App.Views;

internal static class Keyboard
{
    /// <summary>Gives the keyboard to a button by its name, a moment later, because it may not be shown yet.</summary>
    public static void MoveFocus(this Visual view, string button) => Dispatcher.UIThread.Post(() =>
        view.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == button && b.IsEffectivelyVisible)?.Focus());
}
