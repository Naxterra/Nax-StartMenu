using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NaxStartMenu.Views;

public sealed partial class AppListTemplateSelector : DataTemplateSelector
{
    public DataTemplate? AppTemplate { get; set; }
    public DataTemplate? HeaderTemplate { get; set; }
    public DataTemplate? FolderTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        HeaderItem => HeaderTemplate,
        FolderItem => FolderTemplate,
        _ => AppTemplate,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
