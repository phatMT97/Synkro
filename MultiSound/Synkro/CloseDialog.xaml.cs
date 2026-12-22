using System.Windows;
using Synkro.Models;

namespace Synkro;

public partial class CloseDialog : Window
{
    public CloseBehavior Choice { get; private set; }
    public bool Remember => RememberCheck.IsChecked == true;

    public CloseDialog() => InitializeComponent();

    private void Minimize_Click(object sender, RoutedEventArgs e) => CloseWith(CloseBehavior.MinimizeToTray);
    private void Exit_Click(object sender, RoutedEventArgs e) => CloseWith(CloseBehavior.Exit);

    private void CloseWith(CloseBehavior choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
