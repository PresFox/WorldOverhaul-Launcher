using Avalonia.Controls;

namespace WorldOverhaul.Injector;

internal sealed partial class LauncherModePage
{
    internal static Task<bool> EnsureSelectionAsync(Window owner, InjectorConfiguration configuration)
    {
        UiAudience.SetCurrentMode(configuration.Settings.UiMode ?? LauncherMode.Player);
        if (configuration.Settings.UiMode != null || SelfTests.SuppressRemoteFeeds) return Task.FromResult(true);

        object? previousContent = owner.Content;
        var previousTitle = owner.Title;
        const string choiceTitle = "WorldOverhaul — Choose your launcher mode";
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        LauncherModePage? page = null;
        bool finished = false;
        void Finish(bool saved)
        {
            if (finished) return;
            finished = true;
            owner.Closed -= OwnerClosed;
            // Do not overwrite content replaced independently while this page
            // was showing. Normal completion restores the original shell whole.
            if (ReferenceEquals(owner.Content, page)) owner.Content = previousContent;
            if (owner.Title == choiceTitle) owner.Title = previousTitle;
            completion.TrySetResult(saved);
        }
        void OwnerClosed(object? sender, EventArgs args) => Finish(false);
        page = new LauncherModePage(configuration, () => Finish(true));
        owner.Closed += OwnerClosed;
        owner.Title = choiceTitle;
        owner.Content = page;
        return completion.Task;
    }
}
