using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>
/// The template for every service on the Services page: a top-level header, the service's state under it, then its actions. A new service
/// is added with one of these, its Header and State bound to its view model, and its buttons as <see cref="Actions"/>.
/// Built in code so the buttons' names stay in the window's scope.
/// </summary>
public sealed class ServiceSection : UserControl
{
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(ServiceSection), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(nameof(State), typeof(string), typeof(ServiceSection), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ActionsProperty =
        DependencyProperty.Register(nameof(Actions), typeof(object), typeof(ServiceSection), new PropertyMetadata(null));

    public ServiceSection()
    {
        var header = new TextBlock { Margin = new Thickness(0, 12, 0, 2), FontSize = 14, FontWeight = FontWeights.SemiBold };
        header.SetBinding(TextBlock.TextProperty, new Binding(nameof(Header)) { Source = this });

        var state = new TextBlock { Margin = new Thickness(0, 0, 0, 4) };
        state.SetBinding(TextBlock.TextProperty, new Binding(nameof(State)) { Source = this });

        var actions = new ContentControl();
        actions.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Actions)) { Source = this });

        Content = new StackPanel { Children = { header, state, actions } };
    }

    /// <summary>The service's top-level label.</summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>The service's state, shown under its label. Bind it to the service's view model.</summary>
    public string State
    {
        get => (string)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>The service's actions (its buttons), shown under its state.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }
}
