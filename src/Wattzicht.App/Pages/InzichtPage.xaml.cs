using Wattzicht.App.ViewModels;

namespace Wattzicht.App.Pages;

/// <summary>De energieadviseur: coach, maandrapport, batterij, contract en vergelijking op één scherm.</summary>
public partial class InzichtPage : ContentPage
{
    private readonly InzichtViewModel _viewModel;

    public InzichtPage(InzichtViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_viewModel.Geladen) await _viewModel.LoadAsync();
    }
}
