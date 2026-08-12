using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using IPhoneBackup.App.Services;

namespace IPhoneBackup.App;

public partial class ModernDialogWindow : Window
{
    public ModernDialogWindow(string title, string message, bool confirmation, bool warning)
    {
        InitializeComponent();
        Title = UiTextLocalizer.ToCurrent("알림");
        DialogAppNameText.Text = UiTextLocalizer.ToCurrent("모바일 사진 백업");
        DialogTitleText.Text = UiTextLocalizer.ToCurrent(title);
        DialogMessageText.Text = UiTextLocalizer.ToCurrent(message);
        SecondaryButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;
        SecondaryButton.Content = UiTextLocalizer.IsEnglish ? "Cancel" : "취소";
        PrimaryButton.Content = confirmation
            ? UiTextLocalizer.IsEnglish ? "Continue" : "계속"
            : UiTextLocalizer.IsEnglish ? "OK" : "확인";
        if (warning)
        {
            IconBackground.Background = new SolidColorBrush(Color.FromRgb(255, 243, 214));
            IconText.Foreground = new SolidColorBrush(Color.FromRgb(190, 112, 0));
            IconText.Text = "\uE7BA";
        }

        MouseLeftButtonDown += (_, args) =>
        {
            if (args.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        };
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
