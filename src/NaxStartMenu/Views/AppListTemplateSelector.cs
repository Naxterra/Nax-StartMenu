using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NaxStartMenu.Views;

public sealed partial class AppListTemplateSelector : DataTemplateSelector
{
    public DataTemplate? AppTemplate { get; set; }
    public DataTemplate? HeaderTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is HeaderItem ? HeaderTemplate : AppTemplate;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
