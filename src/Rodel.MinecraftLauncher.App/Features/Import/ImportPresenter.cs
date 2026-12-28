// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.App.Controls;
using Sprout;
using Sprout.Popups;

namespace Rodel.MinecraftLauncher.App.Features.Import;

internal sealed class ImportPresenter : IDisposable
{
    private readonly Window _window;
    private readonly ImportController _controller;
    private PopupHandle? _popup;

    internal ImportPresenter(Window window, ImportController controller)
    {
        _window = window;
        _controller = controller;
    }

    internal void Show(string? serverId = null)
    {
        if (ModalPopup.IsOpen(_window))
            return;
        _controller.Reset(serverId);
        ImportPopup? content = null;
        _popup = ModalPopup.Show(_window, close => content = new ImportPopup(_controller, _window, close), new()
        {
            PreferredWidth = 544f,
            Automation = new()
            {
                Name = Resources.ImportInstance,
                AutomationId = "import.popup",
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