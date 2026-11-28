using Avalonia.Controls;
using BootAssistant.App.Services;

namespace BootAssistant.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        ApplyColumnHeaders();
        Localizer.Instance.LanguageChanged += ApplyColumnHeaders;
        DetachedFromVisualTree += (_, _) => Localizer.Instance.LanguageChanged -= ApplyColumnHeaders;
    }

    private void ApplyColumnHeaders()
    {
        Localizer l = Localizer.Instance;
        if (HistoryGrid.Columns.Count >= 6)
        {
            HistoryGrid.Columns[0].Header = l["History_ColTime"];
            HistoryGrid.Columns[1].Header = l["History_ColTask"];
            HistoryGrid.Columns[2].Header = l["History_ColTrigger"];
            HistoryGrid.Columns[3].Header = l["History_ColDuration"];
            HistoryGrid.Columns[4].Header = l["History_ColExitCode"];
            HistoryGrid.Columns[5].Header = l["History_ColStatus"];
        }
    }
}
