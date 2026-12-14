using Coworker.Dictation;
using Coworker.Models;
using Coworker.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace Coworker.Pages;

public sealed partial class MeetingsPage : Page
{
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(15) };
    private CancellationTokenSource? _lifetime;
    private Meeting[] _meetings = [];
    private Meeting? _selected;
    private int _revision;

    public MeetingsPage()
    {
        InitializeComponent();
        _poll.Tick += async (_, _) => { if (Overlay.Visibility == Visibility.Collapsed) await LoadAsync(_selected?.Id); };
        Loaded += async (_, _) =>
        {
            _lifetime = new();
            DictationController.Shared.StateChanged += OnDictation;
            TranscribeState.Changed += UpdateQuick;
            MeetingRecording.Shared.Changed += UpdateNewButton;
            UpdateNewButton();
            await LoadAsync();
        };
        Unloaded += (_, _) =>
        {
            ++_revision;
            _poll.Stop();
            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
            DictationController.Shared.StateChanged -= OnDictation;
            TranscribeState.Changed -= UpdateQuick;
            MeetingRecording.Shared.Changed -= UpdateNewButton;
        };
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private static void Set(TextBlock label, string? value)
    {
        label.Text = value ?? "";
        label.Visibility = Visible(!string.IsNullOrWhiteSpace(value));
    }

    private void UpdateNewButton() => NewButton.IsEnabled = MeetingRecording.Shared.State == MeetingRecording.Phase.Idle;

    private async Task LoadAsync(string? id = null)
    {
        if (_lifetime == null) return;
        var ct = _lifetime.Token;
        var revision = ++_revision;
        _poll.Stop();
        try
        {
            if (id == null)
            {
                var rows = await ApiService.Shared.GetMeetings(ct);
                if (revision != _revision) return;
                _meetings = rows;
                Filter();
                if (rows.Any(m => m.Active)) _poll.Start();
            }
            else
            {
                var meeting = await ApiService.Shared.GetMeeting(id, ct);
                if (revision != _revision) return;
                ShowDetails(meeting);
                if (meeting.Active) _poll.Start();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (revision != _revision) return;
            Empty.Visibility = Visibility.Collapsed;
            Set(_selected == null ? Notice : DetailStatus, ex is ApiException api ? api.Message : "Couldn’t load meetings. Try refreshing.");
        }
    }

    private void Filter()
    {
        var query = SearchBox.Visibility == Visibility.Visible ? SearchBox.Text.Trim() : "";
        var rows = _meetings.Where(m => m.Matches(query)).Select(m => new
        {
            m.Id, m.Caption, m.Name, m.Preview, m.Actions, m.Badge,
            LiveVisibility = Visible(m.Status == "recording"),
            BadgeVisibility = Visible(m.Status != "recording"),
            ClockVisibility = Visible(m.Status == "done"),
            SummaryVisibility = Visible(m.Preview.Length != 0),
            StepVisibility = Visible(m.Actions.Length != 0)
        }).ToList();
        Cards.ItemsSource = rows;
        Empty.Visibility = Visible(_meetings.Length == 0 && query.Length == 0);
        Set(Notice, rows.Count == 0 && query.Length > 0 ? "No matching meetings." : "");
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();
    private async void Refresh(object sender, RoutedEventArgs e) => await LoadAsync();
    private void ToggleSearch(object sender, RoutedEventArgs e)
    {
        bool open = SearchBox.Visibility != Visibility.Visible;
        SearchBox.Visibility = Visible(open);
        if (open) SearchBox.Focus(FocusState.Programmatic);
        else
        {
            // A collapsed TextBox can defer TextChanged until it is visible again.
            SearchBox.Text = "";
            Filter();
        }
    }

    private async void OpenMeeting(object sender, RoutedEventArgs e) =>
        await LoadAsync(Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId((Button)sender));

    private void ShowDetails(Meeting meeting)
    {
        if (_selected == null) Details.ChangeView(null, 0, null, true);
        _selected = meeting;
        ListViewHost.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        DetailName.Text = meeting.Name;
        Set(DetailStatus, $"{meeting.Caption}  ·  {meeting.Badge}");
        Set(Notes, meeting.Preview);
        Set(Points, meeting.Points is { Length: > 0 } points ? "Key points\n\n• " + string.Join("\n• ", points) : "");
        Set(NextSteps, meeting.Steps is { Length: > 0 } steps ? "Next steps\n\n" + string.Join("\n",
            steps.Select(s => (s.Done == true ? "✓ " : "• ") + s.Task + (string.IsNullOrWhiteSpace(s.Owner) ? "" : $"  ({s.Owner})"))) : "");
        Set(Transcript, meeting.Transcript);
        TranscriptHeader.Visibility = Transcript.Visibility;
        StopBot.Visibility = Visible(meeting.CanStop);
    }

    private async void Back(object sender, RoutedEventArgs e)
    {
        _selected = null;
        Details.Visibility = Visibility.Collapsed;
        ListViewHost.Visibility = Visibility.Visible;
        await LoadAsync();
    }

    private async void OnStopBot(object sender, RoutedEventArgs e)
    {
        if (_selected is not { CanStop: true } meeting || _lifetime == null) return;
        _poll.Stop();
        var revision = ++_revision;
        StopBot.IsEnabled = false;
        try
        {
            var stopped = await ApiService.Shared.StopNotetaker(meeting.Id, _lifetime.Token);
            if (revision == _revision) { ShowDetails(stopped); if (stopped.Active) _poll.Start(); }
        }
        catch (Exception ex)
        {
            if (revision == _revision) Set(DetailStatus, ex is ApiException api ? api.Message : "Couldn’t stop the notetaker. Try again.");
        }
        finally { StopBot.IsEnabled = true; }
    }

    private void ShowNew(object sender, RoutedEventArgs e)
    {
        TitleBox.Text = LinkBox.Text = "";
        NewTitle.Text = "New meeting";
        Set(Error, "");
        Options.Visibility = Visibility.Visible;
        Quick.Visibility = Visibility.Collapsed;
        ListViewHost.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        TitleBox.Focus(FocusState.Programmatic);
    }

    private void Dismiss()
    {
        ListViewHost.IsEnabled = true;
        Overlay.Visibility = Visibility.Collapsed;
        NewButton.Focus(FocusState.Programmatic);
    }

    private void CloseNew(object sender, RoutedEventArgs e) => Dismiss();

    private void OnOverlayKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && CloseButton.IsEnabled)
        {
            Dismiss();
            e.Handled = true;
        }
    }

    private void StartRecording(object sender, RoutedEventArgs e)
    {
        var error = MeetingRecording.Shared.Start(TitleBox.Text.Trim(), IncludeSystem.IsChecked == true);
        if (error == null) Dismiss();
        else Set(Error, error);
    }

    private void LinkChanged(object sender, TextChangedEventArgs e) =>
        SendButton.IsEnabled = Uri.TryCreate(LinkBox.Text.Trim(), UriKind.Absolute, out var address) && address.Scheme == "https";

    private async void Send(object sender, RoutedEventArgs e)
    {
        if (_lifetime == null || !SendButton.IsEnabled) return;
        Options.IsEnabled = CloseButton.IsEnabled = false;
        try
        {
            var meeting = await ApiService.Shared.SendNotetaker(LinkBox.Text.Trim(), _lifetime.Token);
            if (_lifetime == null) return;
            Dismiss();
            Set(Notice, "");
            SearchBox.Text = "";
            await LoadAsync(meeting.Id);
        }
        catch (Exception ex)
        {
            if (_lifetime != null) Set(Error, ex is ApiException api ? api.Message : "Couldn’t send the notetaker. Check the link.");
        }
        finally { Options.IsEnabled = CloseButton.IsEnabled = true; }
    }

    // Retain the former single-note action and Copy without adding a second navigation destination.
    private void OpenQuick(object sender, RoutedEventArgs e)
    {
        Set(Error, "");
        Options.Visibility = Visibility.Collapsed;
        Quick.Visibility = Visibility.Visible;
        NewTitle.Text = "Quick dictation";
        UpdateQuick();
        DictateButton.Focus(FocusState.Programmatic);
    }

    private void OnDictation(DictationState state) => UpdateQuick();

    private void UpdateQuick()
    {
        if (Quick.Visibility != Visibility.Visible || Overlay.Visibility != Visibility.Visible) return;
        var state = DictationController.Shared.State;
        DictateButton.Content = state is DictationState.Recording or DictationState.Starting ? "Stop dictation" : "Start dictation";
        DictateButton.IsEnabled = state is DictationState.Idle or DictationState.Recording;
        Set(DictationStatus, TranscribeState.StatusMessage);
        Set(Latest, TranscribeState.LatestText);
        CopyLatest.Visibility = Latest.Visibility;
    }

    private async void ToggleDictation(object sender, RoutedEventArgs e)
    {
        var controller = DictationController.Shared;
        if (controller.State == DictationState.Recording) await controller.StopAsync();
        else if (controller.State == DictationState.Idle) controller.Start();
    }

    private void CopyNote(object sender, RoutedEventArgs e) => Copy(Latest.Text);
    private void CopyTranscript(object sender, RoutedEventArgs e) => Copy(Transcript.Text);
    private static void Copy(string value)
    {
        var data = new DataPackage();
        data.SetText(value);
        Clipboard.SetContent(data);
    }
}
