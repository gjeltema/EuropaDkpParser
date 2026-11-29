// -----------------------------------------------------------------------
// AuctioneerOverlayViewModel.cs Copyright 2026 Craig Gjeltema
// -----------------------------------------------------------------------

namespace EuropaDkpParser.ViewModels;

using System.Windows.Threading;
using DkpParser;
using DkpParser.LiveTracking;
using EuropaDkpParser.Utility;
using Gjeltema.Logging;
using Prism.Commands;

internal sealed class AuctioneerOverlayViewModel : OverlayViewModelBase, IAuctioneerOverlayViewModel
{
    private const string LogPrefix = $"[{nameof(AuctioneerOverlayViewModel)}]";
    private readonly ActiveBidTracker _activeBidTracker;
    private readonly IDkpParserSettings _settings;
    private readonly TimeSpan _updateInterval = TimeSpan.FromSeconds(2);
    private readonly DispatcherTimer _updateTimer;
    private DateTime _nextForcedUpdate = DateTime.MinValue;

    public AuctioneerOverlayViewModel(IOverlayViewFactory viewFactory, IDkpParserSettings settings, IEqLogTailFile eqLogTailFile, ICharacterInfo characterInfo)
        : base(viewFactory)
    {
        _settings = settings;

        AllowResizing = true;
        ActiveAuctions = [];

        XPos = _settings.AuctionOverlayXLoc;
        YPos = _settings.AuctionOverlayYLoc;
        Width = _settings.AuctionOverlayWidth;
        Height = _settings.AuctionOverlayHeight;

        _activeBidTracker = new(settings, eqLogTailFile, characterInfo);
        _updateTimer = new(_updateInterval, DispatcherPriority.Normal, HandleUpdate, Dispatcher.CurrentDispatcher);

        CopySelectedSpentCallToClipboardCommand = new DelegateCommand(CopySelectedSpentCallToClipboard, () => SelectedSpentMessageToPaste != null)
            .ObservesProperty(() => SelectedSpentMessageToPaste);
        CopyMultiSpentCallToClipboardCommand = new DelegateCommand(CopyMultiSpentCallToClipboard, () => !string.IsNullOrWhiteSpace(MultiSpentCallToPaste))
            .ObservesProperty(() => MultiSpentCallToPaste);
        CopySelectedStatusMessageToClipboardCommand = new DelegateCommand(CopySelectedStatusMessageToClipboard,
            () => SelectedActiveAuction != null && _activeBidTracker.Bids.Any(x => x.ParentAuctionId == SelectedActiveAuction?.Id))
            .ObservesProperty(() => SelectedActiveAuction);
        CycleToNextStatusMarkerCommand = new DelegateCommand(CycleToNextStatusMarker);
        SetActiveAuctionToCompletedCommand = new DelegateCommand(SetActiveAuctionToCompleted, () => SelectedActiveAuction != null)
            .ObservesProperty(() => SelectedActiveAuction);
        SetAllAuctionsToCompletedCommand = new DelegateCommand(SetAllAuctionsToCompleted);

        CurrentStatusMarker = _activeBidTracker.GetNextStatusMarkerForSelection("");

        _activeBidTracker.StartTracking();
    }

    public ICollection<LiveAuctionDisplay> ActiveAuctions
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
                RefreshDisplayControls();
        }
    }

    public DelegateCommand CopyMultiSpentCallToClipboardCommand { get; }

    public DelegateCommand CopySelectedSpentCallToClipboardCommand { get; }

    public DelegateCommand CopySelectedStatusMessageToClipboardCommand { get; }

    public string CurrentStatusMarker { get; private set => SetProperty(ref field, value); }

    public DelegateCommand CycleToNextStatusMarkerCommand { get; }

    public string MultiSpentCallToPaste { get; private set => SetProperty(ref field, value); }

    public LiveAuctionDisplay SelectedActiveAuction
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                UpdateActiveAuctionSelected(field);
        }
    }

    public ICollection<LiveAuctionDisplay> SelectedActiveAuctions { get; set; } = [];

    public SuggestedSpentCall SelectedSpentMessageToPaste { get; set => SetProperty(ref field, value); }

    public DelegateCommand SetActiveAuctionToCompletedCommand { get; }

    public DelegateCommand SetAllAuctionsToCompletedCommand { get; }

    public ICollection<SuggestedSpentCall> SpentMessagesToPaste { get; private set => SetProperty(ref field, value); }

    protected override void HandleClose()
    {
        _updateTimer.Stop();
        _activeBidTracker.StopTracking();
    }

    protected override void SaveLocation()
    {
        Log.Debug($"{LogPrefix} Saving overlay location and size.");
        _settings.AuctionOverlayXLoc = XPos;
        _settings.AuctionOverlayYLoc = YPos;
        _settings.AuctionOverlayWidth = Width;
        _settings.AuctionOverlayHeight = Height;
        _settings.SaveSettings();
    }

    private void CopyMultiSpentCallToClipboard()
    {
        if (string.IsNullOrWhiteSpace(MultiSpentCallToPaste))
            return;

        Clip.Copy(MultiSpentCallToPaste);
    }

    private void CopySelectedSpentCallToClipboard()
    {
        SuggestedSpentCall selectedSpentCall = SelectedSpentMessageToPaste;
        if (selectedSpentCall == null)
            return;

        string spentCallWithLink = _activeBidTracker.GetSpentMessageWithLink(selectedSpentCall);
        Clip.Copy(spentCallWithLink);

        bool mayBeSnipe = _activeBidTracker.CheckIfSnipe(selectedSpentCall);
        if (mayBeSnipe)
        {
            System.Media.SystemSounds.Exclamation.Play();
            MessageDialog.ShowDialog($"Possible snipe by {selectedSpentCall.Winner}.", "Possible Snipe");
        }

        SelectedActiveAuction?.HasNewBidsAdded = false;
    }

    private void CopySelectedStatusMessageToClipboard()
    {
        StatusMarker marker = _activeBidTracker.GetStatusMarkerFromSelectionString(CurrentStatusMarker);
        string selectedStatsuMessage = _activeBidTracker.GetStatusMessage(SelectedActiveAuction?.Auction, marker, true);
        if (selectedStatsuMessage == null)
            return;

        Clip.Copy(selectedStatsuMessage);

        SelectedActiveAuction?.HasNewBidsAdded = false;
    }

    private void CycleToNextStatusMarker()
    {
        CurrentStatusMarker = _activeBidTracker.GetNextStatusMarkerForSelection(CurrentStatusMarker);
    }

    private void HandleUpdate(object sender, EventArgs e)
    {
        if (!_activeBidTracker.Updated && DateTime.Now < _nextForcedUpdate)
            return;

        UpdateDisplay();
    }

    private void RefreshDisplayControls()
    {
        if (IsInMoveMode)
            return;

        if (ActiveAuctions.Count == 0)
        {
            if (ContentIsVisible)
            {
                Log.Debug($"{LogPrefix} No more active auctions - hiding overlay.");
                HideOverlay();
            }
        }
        else
        {
            if (!ContentIsVisible)
            {
                Log.Debug($"{LogPrefix} New active auctions - showing overlay.");
                ShowOverlay();
            }
        }
    }

    private void SetActiveAuctionToCompleted()
    {
        if (SelectedActiveAuctions.Count == 0)
            return;

        ICollection<LiveAuctionDisplay> selectedAuctions = [.. SelectedActiveAuctions];
        SelectedActiveAuction = null;

        foreach (LiveAuctionDisplay selectedAuction in selectedAuctions)
        {
            _activeBidTracker.SetAuctionToCompleted(selectedAuction.Auction);
        }
    }

    private void SetAllAuctionsToCompleted()
    {
        SelectedActiveAuction = null;
        foreach (LiveAuctionDisplay auction in ActiveAuctions)
        {
            _activeBidTracker.SetAuctionToCompleted(auction.Auction);
        }
    }

    private void UpdateActiveAuctionSelected(LiveAuctionDisplay selectedAuction)
    {
        // SelectedAuction should only be set to null when the ActiveAuctions collection is refreshed
        // in UpdateDisplay.  Therefore, dont clear out SuggestedSpents if SelectedSpent is null, let 
        // UpdateDisplay handle it.
        if (selectedAuction == null)
            return;

        SuggestedSpentCall selectedSpent = SelectedSpentMessageToPaste;
        SpentMessagesToPaste = _activeBidTracker.GetSpentInfoForCurrentHighBids(selectedAuction.Auction, true);

        if (SpentMessagesToPaste.Count == 0)
            return;

        if (selectedSpent != null)
        {
            SuggestedSpentCall matchingSpent = SpentMessagesToPaste.FirstOrDefault(x => x.Winner == selectedSpent.Winner
                && x.ItemName == selectedSpent.ItemName
                && x.DkpSpent == selectedSpent.DkpSpent);

            SelectedSpentMessageToPaste = matchingSpent ?? SpentMessagesToPaste.First();
        }
        else
        {
            SelectedSpentMessageToPaste = SpentMessagesToPaste.First();
        }
    }

    private void UpdateDisplay()
    {
        _activeBidTracker.Updated = false;

        LiveAuctionDisplay selectedAuction = SelectedActiveAuction;
        SuggestedSpentCall selectedSpent = SelectedSpentMessageToPaste;
        ActiveAuctions = _activeBidTracker.ActiveAuctions
            .OrderByDescending(x => x.Timestamp)
            .Select(x => new LiveAuctionDisplay(x))
            .ToList();

        if (selectedAuction != null)
        {
            LiveAuctionDisplay matchingAuction = ActiveAuctions.FirstOrDefault(x => x.Id == selectedAuction.Id);
            SelectedActiveAuction = matchingAuction;

            if (matchingAuction != null && SpentMessagesToPaste.Count > 0)
            {
                if (selectedSpent != null)
                {
                    SuggestedSpentCall matchingSpent = SpentMessagesToPaste.FirstOrDefault(x => x.Winner == selectedSpent.Winner
                        && x.ItemName == selectedSpent.ItemName
                        && x.DkpSpent == selectedSpent.DkpSpent);

                    SelectedSpentMessageToPaste = matchingSpent ?? SpentMessagesToPaste.First();
                }
                else
                {
                    SelectedSpentMessageToPaste = SpentMessagesToPaste.First();
                }
            }
            else
            {
                SpentMessagesToPaste = [];
            }
        }
        else if (ActiveAuctions.Count > 0)
        {
            LiveAuctionDisplay firstAuction = ActiveAuctions.First();
            SelectedActiveAuction = firstAuction;
        }
        else
        {
            SpentMessagesToPaste = [];
        }

        MultiSpentCallToPaste = SpentMessagesToPaste?.Count > 1
            ? MultiSpentCallToPaste = _activeBidTracker.GetMultiSpentMessage(SpentMessagesToPaste, SelectedActiveAuction.Auction.IsRoll)
            : string.Empty;

        _nextForcedUpdate = DateTime.Now.AddSeconds(10);
    }
}

public interface IAuctioneerOverlayViewModel : IOverlayViewModel
{
    ICollection<LiveAuctionDisplay> ActiveAuctions { get; }

    DelegateCommand CopyMultiSpentCallToClipboardCommand { get; }

    DelegateCommand CopySelectedSpentCallToClipboardCommand { get; }

    DelegateCommand CopySelectedStatusMessageToClipboardCommand { get; }

    string CurrentStatusMarker { get; }

    DelegateCommand CycleToNextStatusMarkerCommand { get; }

    string MultiSpentCallToPaste { get; }

    LiveAuctionDisplay SelectedActiveAuction { get; set; }

    ICollection<LiveAuctionDisplay> SelectedActiveAuctions { get; set; }

    SuggestedSpentCall SelectedSpentMessageToPaste { get; set; }

    DelegateCommand SetActiveAuctionToCompletedCommand { get; }

    DelegateCommand SetAllAuctionsToCompletedCommand { get; }

    ICollection<SuggestedSpentCall> SpentMessagesToPaste { get; }
}
