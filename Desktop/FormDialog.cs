using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MarketplaceDesktop;

sealed class FormDialog : Window
{
    private readonly StackPanel fields = new();
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    public FormDialog(Window owner, string title, string confirm = "Сохранить", double width = 490)
    {
        Owner = owner;
        Title = title;
        Width = width;
        MaxHeight = Math.Min(700, owner.ActualHeight - 20);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var panel = new DockPanel { Margin = new Thickness(22) };
        var heading = new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 15) };
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        buttons.Margin = new Thickness(0, 14, 0, 0);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = panel;

        buttons.Children.Add(new Button { Content = confirm == "" ? "Закрыть" : "Отмена", IsCancel = true });
        if (confirm != "")
        {
            var submit = new Button { Content = confirm, IsDefault = true, Style = (Style)FindResource("Primary") };
            submit.Click += (_, _) => DialogResult = true;
            buttons.Children.Add(submit);
        }
    }

    public T Field<T>(string label, T control) where T : Control
    {
        var caption = new Label { Content = label, Target = control, Padding = new Thickness(0, 3, 0, 2) };
        fields.Children.Add(caption);
        control.Margin = new Thickness(0, 0, 0, 8);
        fields.Children.Add(control);
        return control;
    }

    public TextBox Text(string label, string value = "", bool multiline = false) =>
        Field(label, new TextBox { Text = value, AcceptsReturn = multiline, MinHeight = multiline ? 66 : 30,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap });
    public PasswordBox Password(string label) => Field(label, new PasswordBox { MinHeight = 31, Padding = new Thickness(7, 4, 7, 4) });
    public CheckBox Flag(string label, bool value)
    {
        var control = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 3, 0, 8) };
        fields.Children.Add(control);
        return control;
    }
    public ComboBox Select(string label, System.Collections.IEnumerable items, string display, int selected = 0) =>
        Field(label, new ComboBox { ItemsSource = items, DisplayMemberPath = display, SelectedIndex = selected });
    public void Note(string text)
    {
        fields.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
    }
}
