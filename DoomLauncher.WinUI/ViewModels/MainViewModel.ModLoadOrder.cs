namespace DoomLauncher.WinUI.ViewModels;

public sealed partial class MainViewModel
{
    private readonly Dictionary<int, IReadOnlyList<int>> _modLoadOrders = new();

    internal IReadOnlyList<int>? GetModLoadOrder(int mainId) => _modLoadOrders.GetValueOrDefault(mainId);

    internal void SetModLoadOrder(int mainId, IReadOnlyList<int> order)
    {
        if (order.Count <= 1)
            _modLoadOrders.Remove(mainId);
        else
            _modLoadOrders[mainId] = order.ToArray();

        if (SelectedGame.GameFileId == mainId)
            OnPropertyChanged(nameof(AddModButtonText));
    }
}
