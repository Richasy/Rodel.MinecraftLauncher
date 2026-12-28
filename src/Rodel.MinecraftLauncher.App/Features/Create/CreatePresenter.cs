// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.App.Controls;
using Sprout;
using Sprout.Popups;

namespace Rodel.MinecraftLauncher.App.Features.Create;

internal sealed class CreatePresenter : IDisposable
{
    private readonly Window _window;
    private readonly CreateController _controller;
    private PopupHandle? _popup;
    private readonly Action<string> _launch;

    internal CreatePresenter(Window window, CreateController controller, Action<string> launch)
    {
        _window = window;
        _controller = controller;
        _launch = launch;
    }

    internal void Show() => ShowFor(null);

    internal void ShowFor(string? instanceId, string? serverId = null)
    {
        if (ModalPopup.IsOpen(_window))
            return;
        _controller.Open(instanceId, serverId);
        CreatePopup? content = null;
        _popup = ModalPopup.Show(_window, close => content = new CreatePopup(_controller, _window, close, _launch), new()
        {
            PreferredWidth = 544f,
            Automation = new()
            {
                Name = Resources.CreateInstance,
                AutomationId = "create.popup",
                IsDialog = true
            },
            OnClosing = () =>
            {
                if (content?.CanClose != false)
                    return false;
                content.RequestClose();
                return true;
            },
        });
    }

    public void Dispose() => _popup?.Close();
}