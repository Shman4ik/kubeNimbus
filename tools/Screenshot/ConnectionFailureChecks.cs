using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using KubeNimbus.App.ViewModels;
using KubeNimbus.App.Views;

namespace KubeNimbus.Screenshot;

/// <summary>
/// A failed connect's way out is on screen without scrolling (2026-12, the owner's report).
/// Retry used to sit under the facts and the whole of the exception's text, so a plugin that
/// printed a page of output left it below the fold, and nothing on screen said it was there.
/// Asserted rather than looked for in the PNG: a button below the viewport renders perfectly,
/// it is just not in the picture.
/// </summary>
internal static class ConnectionFailureChecks
{
    internal static void RetryInView(Window window)
    {
        var view = window.GetVisualDescendants().OfType<ConnectionFailureView>().FirstOrDefault(v => v.IsEffectivelyVisible)
            ?? throw new InvalidOperationException("The connection-failure scenario shows no ConnectionFailureView.");
        var failure = (ConnectionFailureViewModel)view.DataContext!;

        // The view's own outer ScrollViewer is its first descendant of that type; the capped
        // one around the exception's text is inside it.
        var page = view.GetVisualDescendants().OfType<ScrollViewer>().First();
        var retry = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, failure.RetryCommand))
            ?? throw new InvalidOperationException("The connection-failure view draws no Retry button.");

        var bottom = retry.TranslatePoint(new Point(0, retry.Bounds.Height), page)
            ?? throw new InvalidOperationException("Retry is not laid out inside the failure view's scroll area.");
        if (bottom.Y > page.Bounds.Height)
        {
            throw new InvalidOperationException(
                $"Retry ends {bottom.Y:0}px down a failure view {page.Bounds.Height:0}px tall: it is below the fold, "
                + "so nobody sees it without scrolling. Keep the actions above the facts and the exception's text.");
        }
    }
}
