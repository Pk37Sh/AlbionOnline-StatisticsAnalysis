using StatisticsAnalysisTool.Network;

// Pêche : les objets vus après la morsure, confirmés par la récompense, sont ajoutés à la récolte.
internal sealed partial class DamageMeter
{
    private bool _bitten, _caught;
    private int _rod;
    private readonly Dictionary<int, long> _seenFish = new(), _wonFish = new();

    public void FishingRequest(OperationCodes code, Dictionary<byte, object> p)
    {
        lock (_sync)
        {
            if (code == OperationCodes.FishingStart)
            {
                EndFishing();
                _rod = (int)Number(p, 2);
            }
            else if (code == OperationCodes.FishingCatch)
            {
                _bitten = true;
                _seenFish.Clear();
                _wonFish.Clear();
            }
            else if (code == OperationCodes.FishingFinish && p.TryGetValue(1, out var ok)) _caught = ok is true;
            else if (code == OperationCodes.FishingCancel) EndFishing();
        }
    }

    // Appelé sous _sync pour chaque événement.
    private void UpdateFishing(EventCodes code, Dictionary<byte, object> p)
    {
        if (!_bitten) return;
        if (code is EventCodes.NewSimpleItem or EventCodes.NewEquipmentItem or EventCodes.NewFurnitureItem)
        {
            var item = (int)Number(p, 1);
            if (item != _rod) _seenFish[item] = Math.Max(1, (long)Number(p, 2));
        }
        else if (code == EventCodes.RewardGranted)
        {
            var item = (int)Number(p, 1);
            if (_seenFish.ContainsKey(item)) _wonFish[item] = Math.Max(1, (long)Number(p, 3));
        }
        else if (code == EventCodes.FishingFinished) EndFishing();
    }

    private void EndFishing()
    {
        if (_caught)
        {
            foreach (var (item, quantity) in _wonFish)
            {
                AddGathering(item, quantity, 0, 0);
                AddMapHarvest(item, quantity);
            }
        }
        _bitten = _caught = false;
        _seenFish.Clear();
        _wonFish.Clear();
    }
}
