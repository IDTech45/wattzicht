using Wattzicht.App.ViewModels;

namespace Wattzicht.App.Pages;

/// <summary>
/// Het scherm waar iemand kwijt kan wat er beter kan.
///
/// <c>scherm</c> komt mee in de route, zodat een opmerking vanaf het dashboard binnenkomt als
/// feedback op dát scherm. Zonder dat begint elke opmerking met uitleggen waar je was.
/// </summary>
[QueryProperty(nameof(Scherm), "scherm")]
public partial class FeedbackPage : ContentPage
{
    private readonly FeedbackViewModel _viewModel;

    public FeedbackPage(FeedbackViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    public string? Scherm
    {
        get => _viewModel.Scherm;
        set => _viewModel.Scherm = value;
    }
}
