using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;

namespace BootAssistant.App.Services;

public partial class ToastMessage : ObservableObject
{
    public ToastMessage(string title, string message, FAInfoBarSeverity severity, Action<ToastMessage> onClose)
    {
        Title = title;
        Message = message;
        Severity = severity;
        CloseCommand = new RelayCommand(() => onClose(this));
    }

    public string Title { get; }
    public string Message { get; }
    public FAInfoBarSeverity Severity { get; }
    public IRelayCommand CloseCommand { get; }
}

public sealed class ToastService
{
    public ObservableCollection<ToastMessage> Messages { get; } = [];

    public void Show(string title, string message, FAInfoBarSeverity severity = FAInfoBarSeverity.Informational, int durationMs = 4200)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ToastMessage item = new(title, message, severity, Dismiss);
            Messages.Insert(0, item);

            while (Messages.Count > 4)
            {
                Messages.RemoveAt(Messages.Count - 1);
            }

            if (durationMs > 0)
            {
                _ = AutoDismissAsync(item, durationMs);
            }
        });
    }

    public void Success(string message, string? title = null) =>
        Show(title ?? Localizer.Instance.Bi("操作成功", "Success"), message, FAInfoBarSeverity.Success);

    public void Info(string message, string? title = null) =>
        Show(title ?? Localizer.Instance.Bi("提示", "Info"), message, FAInfoBarSeverity.Informational);

    public void Warn(string message, string? title = null) =>
        Show(title ?? Localizer.Instance.Bi("注意", "Warning"), message, FAInfoBarSeverity.Warning, 6000);

    public void Error(string message, string? title = null) =>
        Show(title ?? Localizer.Instance.Bi("错误", "Error"), message, FAInfoBarSeverity.Error, 8000);

    public void Dismiss(ToastMessage item)
    {
        Dispatcher.UIThread.Post(() => Messages.Remove(item));
    }

    private async Task AutoDismissAsync(ToastMessage item, int durationMs)
    {
        await Task.Delay(durationMs);
        Dismiss(item);
    }
}
