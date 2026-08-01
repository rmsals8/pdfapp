using MauiApp1.ViewModels;

namespace MauiApp1.Views;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    // Slider의 DragCompleted는 이벤트라 커맨드 바인딩이 안 되므로 코드비하인드에서 연결한다.
    private async void OnAdjustmentDragCompleted(object? sender, EventArgs e)
    {
        if (_viewModel.ApplyAdjustmentsCommand.CanExecute(null))
            await _viewModel.ApplyAdjustmentsCommand.ExecuteAsync(null);
    }

    private async void OnAutoExposureToggled(object? sender, ToggledEventArgs e)
    {
        if (_viewModel.ToggleAutoExposureCommand.CanExecute(null))
            await _viewModel.ToggleAutoExposureCommand.ExecuteAsync(null);
    }
}
