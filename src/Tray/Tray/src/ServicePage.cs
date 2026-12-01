using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>
/// The one layout for a service on any page: a title (h1 at <see cref="HeadingLevel"/> 1, h2 at 2), padding, then the service's details.
/// The status page uses it at level 1 with its state, sessions and endpoint; each service block uses it at level 2 with its state and actions.
/// Built in code so the details' names stay in the window's scope.
/// </summary>
public sealed class ServicePage : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ServicePage), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DetailsProperty =
        DependencyProperty.Register(nameof(Details), typeof(object), typeof(ServicePage), new PropertyMetadata(null));

    public static readonly DependencyProperty HeadingLevelProperty =
        DependencyProperty.Register(nameof(HeadingLevel), typeof(int), typeof(ServicePage), new PropertyMetadata(1, (d, _) => ((ServicePage)d).ApplyHeading()));

    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold };

    public ServicePage()
    {
        _title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = this });
        ApplyHeading();

        var details = new ContentControl();
        details.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Details)) { Source = this });

        Content = new StackPanel { Margin = new Thickness(8), Children = { _title, details } };
    }

    /// <summary>1 for the page's own title (h1), 2 for a section under it (h2).</summary>
    public int HeadingLevel
    {
        get => (int)GetValue(HeadingLevelProperty);
        set => SetValue(HeadingLevelProperty, value);
    }

    private void ApplyHeading()
    {
        var h1 = HeadingLevel == 1;
        _title.FontSize = h1 ? 20 : 16;
        _title.Margin = h1 ? new Thickness(0, 8, 0, 12) : new Thickness(0, 12, 0, 4);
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
