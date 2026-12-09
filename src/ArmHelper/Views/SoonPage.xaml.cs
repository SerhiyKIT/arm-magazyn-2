using System.Windows.Controls;

namespace ArmHelper.Views;

/// <summary>Заглушка розділу, який ще не зроблено.</summary>
public partial class SoonPage : UserControl
{
    public SoonPage(string title, string text)
    {
        InitializeComponent();
        Head.Text = title;
        Body.Text = text;
    }
}
