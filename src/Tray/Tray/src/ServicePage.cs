using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>
/// The template for a service's status page: a top-level title (h1), padding, then the service's details (its state, sessions, endpoint).
/// Built in code, like <see cref="ServiceSection"/>, so each service's status page uses the same layout.
/// </summary>
public sealed class ServicePage : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ServicePage), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DetailsProperty =
        DependencyProperty.Register(nameof(Details), typeof(object), typeof(ServicePage), new PropertyMetadata(null));

    public ServicePage()
    {
        var title = new TextBlock { Margin = new Thickness(0, 8, 0, 12), FontSize = 20, FontWeight = FontWeights.SemiBold };
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = this });

        var details = new ContentControl();
        details.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Details)) { Source = this });

        Content = new StackPanel { Margin = new Thickness(8), Children = { title, details } };
    }

    /// <summary>The service's top-level title.</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The service's details, shown under the title: its state, sessions and endpoint.</summary>
    public object? Details
    {
        get => GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }
}
