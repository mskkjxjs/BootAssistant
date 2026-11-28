using BootAssistant.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BootAssistant.App.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    public Localizer L => Localizer.Instance;
}
