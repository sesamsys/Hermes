using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - Recording voice messages (not on macOS yet)
    //
    // Recording (the time; Stop or Esc stops it), then recorded: play it back, then Send or
    // Delete. Send while recording stops and sends at once. Only Delete discards it, or opening
    // another chat (it's for the chat it was recorded in).

    private VoiceRecorder? _recorder;                         // recording
    private (string Path, TimeSpan Length)? _recorded;         // stopped, not sent yet
    private string? _recordingThread;                         // the chat it's for
    private bool _recorderBusy;                               // starting or stopping: clicks wait
    private MediaPlayer? _reviewPlayer;

    /// <summary>Shorter than this is taken as a slip, and not kept.</summary>
    private static readonly TimeSpan ShortestVoiceMessage = TimeSpan.FromSeconds(1);

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder is not null || _recorded is not null || _recorderBusy || Store.OpenChat is not { } chat)
        {
            return;
        }
        _recorderBusy = true;
        try
        {
            // A voice message playing in the chat would be recorded too.
            VoicePlayer.Shared.Stop();
            var recorder = await VoiceRecorder.Start();
            if (Store.OpenChat?.Id != chat.Id)
            {
                // Another chat opened while the microphone started.
                await recorder.Cancel();
                return;
            }
            _recorder = recorder;
            _recordingThread = chat.Id;
            ShowVoiceBar(recording: true);
            ShowRecordingTime(recorder).Forget();
        }
        catch (VoiceRecorderException ex)
        {
            Store.Error = ex.Message;
        }
        finally
        {
            _recorderBusy = false;
        }
    }

    private void StopRecording_Click(object sender, RoutedEventArgs e) => StopRecording().Forget();

    /// <summary>Stops recording and keeps it, to listen to; true if there's one to send.</summary>
    private async Task<bool> StopRecording()
    {
        if (_recorder is not { } recorder || _recorderBusy)
        {
            return _recorded is not null;
        }
        _recorderBusy = true;
        try
        {
            _recorder = null;
            var length = await recorder.Finish();
            if (length < ShortestVoiceMessage)
            {
                AppData.DeleteFolder(Path.GetDirectoryName(recorder.Path)!);
                Store.Error = "The voice message was too short.";
                HideVoiceBar();
                return false;
            }
            _recorded = (recorder.Path, length);
            ShowVoiceBar(recording: false);
            return true;
        }
        finally
        {
            _recorderBusy = false;
        }
    }

    private async void SendRecording_Click(object sender, RoutedEventArgs e)
    {
        if (_recorderBusy || _recordingThread is not { } threadId || !await StopRecording() || _recorded is not { } recorded)
        {
            return;
        }
        HideVoiceBar();
        await Store.SendVoice(threadId, recorded.Path, recorded.Length);
    }

    private void DeleteRecording_Click(object sender, RoutedEventArgs e) => DeleteRecording().Forget();

    /// <summary>Opening another chat (or logging out, which closes the chat) drops the voice message.</summary>
    private void CancelRecordingIfAnotherChat()
    {
        if (_recordingThread is not null && Store.OpenChat?.Id != _recordingThread)
        {
            DeleteRecording().Forget();
        }
    }

    private async Task DeleteRecording()
    {
        if (_recorderBusy)
        {
            return;
        }
        var recorder = _recorder;
        var recorded = _recorded;
        HideVoiceBar();
        if (recorder is not null)
        {
            _recorderBusy = true;
            try
            {
                await recorder.Cancel();
            }
            finally
            {
                _recorderBusy = false;
            }
        }
        else if (recorded is { } done)
        {
            AppData.DeleteFolder(Path.GetDirectoryName(done.Path)!);
        }
    }

    // MARK: Showing it

    private void ShowVoiceBar(bool recording)
    {
        ComposeRow.Visibility = Visibility.Collapsed;
        RecordingRow.Visibility = Visibility.Visible;
        RecordingPanel.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
        RecordingTime.Text = "0:00";
        RecordingDot.Opacity = 1;
        ReviewProgress.Value = 0;
        ReviewGlyph.Glyph = Glyphs.Play;
        if (_recorded is { } recorded)
        {
            ReviewTime.Text = Clock(recorded.Length);
        }
    }

    /// <summary>Back to the message field; whatever was recorded is no longer offered.</summary>
    private void HideVoiceBar()
    {
        StopReview();
        _recorder = null;
        _recorded = null;
        _recordingThread = null;
        ComposeRow.Visibility = Visibility.Visible;
        RecordingRow.Visibility = Visibility.Collapsed;
        Compose.Focus(FocusState.Programmatic);
    }

    /// <summary>The time recorded so far, with a blinking dot, until it stops.</summary>
    private async Task ShowRecordingTime(VoiceRecorder recorder)
    {
        // A delay, not a DispatcherQueueTimer (see ChatsView.xaml.cs: one only referred to here
        // could be collected before it fires).
        while (_recorder == recorder)
        {
            var elapsed = recorder.Elapsed;
            RecordingTime.Text = Clock(elapsed);
            RecordingDot.Opacity = elapsed.Milliseconds < 500 ? 1 : 0.3;
            await Task.Delay(250);
        }
    }

    private static string Clock(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    // MARK: Listening to it

    private void PlayRecording_Click(object sender, RoutedEventArgs e)
    {
        if (_recorded is not { } recorded)
        {
            return;
        }
        if (_reviewPlayer is { } playing)
        {
            if (playing.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
            {
                playing.Pause();
            }
            else
            {
                playing.Play();
            }
            return;
        }
        VoicePlayer.Shared.Stop();
        var player = new MediaPlayer
        {
            AudioCategory = MediaPlayerAudioCategory.Communications,
            AutoPlay = false,
            Source = MediaSource.CreateFromUri(new Uri(recorded.Path)),
        };
        // Its events come on another thread.
        player.PlaybackSession.PlaybackStateChanged += (session, _) =>
        {
            var state = session.PlaybackState;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_reviewPlayer == player)
                {
                    ReviewGlyph.Glyph = state == MediaPlaybackState.Playing ? Glyphs.Pause : Glyphs.Play;
                }
            });
        };
        player.MediaEnded += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_reviewPlayer == player)
            {
                // From the start again next time.
                player.PlaybackSession.Position = TimeSpan.Zero;
                ShowReviewPosition(player, recorded.Length);
                ReviewGlyph.Glyph = Glyphs.Play;
            }
        });
        _reviewPlayer = player;
        player.Play();
        ShowReviewProgress(player, recorded.Length).Forget();
    }

    private async Task ShowReviewProgress(MediaPlayer player, TimeSpan length)
    {
        while (_reviewPlayer == player)
        {
            ShowReviewPosition(player, length);
            await Task.Delay(100);
        }
    }

    private void ShowReviewPosition(MediaPlayer player, TimeSpan length)
    {
        var session = player.PlaybackSession;
        // The file's own length once it's open (the recording's is a little longer).
        var total = session.NaturalDuration > TimeSpan.Zero ? session.NaturalDuration : length;
        var position = session.Position;
        ReviewProgress.Value = total > TimeSpan.Zero ? Math.Clamp(position / total, 0, 1) : 0;
        ReviewTime.Text = position > TimeSpan.Zero ? $"{Clock(position)} / {Clock(total)}" : Clock(total);
    }

    private void StopReview()
    {
        if (_reviewPlayer is { } player)
        {
            _reviewPlayer = null;
            player.Pause();
            player.Source = null;
            player.Dispose();
        }
    }
}
