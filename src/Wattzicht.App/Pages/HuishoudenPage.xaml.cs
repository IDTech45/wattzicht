using Wattzicht.App.ViewModels;

namespace Wattzicht.App.Pages;

/// <summary>Wie er in deze woning meekijkt, een huisgenoot uitnodigen, deelnemen of verlaten.</summary>
public partial class HuishoudenPage : ContentPage
{
    private readonly HuishoudenViewModel _viewModel;

    public HuishoudenPage(HuishoudenViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.LadenCommand.Execute(null);
    }
}
