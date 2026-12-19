using System.Windows;

namespace LiKanhaiTools;

public partial class EffectGuideWindow : Window
{
    public EffectGuideWindow()
    {
        InitializeComponent();
        GuideGrid.ItemsSource = TacticCatalog.EffectGuides;
        Loaded += (_, _) =>
        {
            if (GuideGrid.Items.Count > 0)
            {
                GuideGrid.SelectedIndex = 0;
                GuideGrid.ScrollIntoView(GuideGrid.Items[0]);
            }
        };
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
