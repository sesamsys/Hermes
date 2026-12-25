using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Hermes.ViewModels;

/// <summary>
/// Plays voice messages in the chat, one at a time (starting another stops the first, as on
/// Messenger), with Windows' MediaPlayer. Its events come on other threads; the voice
/// message's row is updated on the UI thread. UI thread only.
/// </summary>
public sealed class VoicePlayer
{
    private static VoicePlayer? _shared;
    public static VoicePlayer Shared => _shared ??= new VoicePlayer();

    /// <summary>The speeds the speed button goes through.</summary>
    private static readonly double[] Speeds = [1, 1.5, 2];

    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;
    private MediaPlayer? _player;
    private AttachmentItem? _current;
    private int _speedIndex;

    private VoicePlayer()
    {
        _timer = _queue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(200);
        _timer.Tick += (_, _) => ShowPosition();
    }

    public double Speed => Speeds[_speedIndex];
    public string SpeedText => Speed == 1 ? "1×" : $"{Speed:0.#}×";

    /// <summary>Plays the voice message, or pauses it if it's the one playing.</summary>
    public async Task Toggle(AttachmentItem item)
    {
        if (item == _current && _player is { } player)
        {
            if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
            {
                player.Pause();
            }
            else
            {
                player.Play();
            }
            return;
        }
        Stop();
        _current = item;
        item.SetVoiceState(playing: false, loading: true);
        var path = await item.VoiceFile();
        if (_current != item)
        {
            return; // Another was started meanwhile.
        }
        if (path is null)
        {
            item.SetVoiceState(playing: false, loading: false, error: "The voice message couldn't be downloaded.");
            _current = null;
            return;
        }
        player = _player ??= CreatePlayer();
        player.Source = MediaSource.CreateFromUri(new Uri(path));
        player.PlaybackSession.PlaybackRate = Speed;
        if (item.Position > 0 && item.Position < item.Duration - 0.5)
        {
            player.PlaybackSession.Position = TimeSpan.FromSeconds(item.Position);
        }
        player.Play();
    }

    /// <summary>Goes to a place in the voice message (only the one playing or paused here).</summary>
    public void Seek(AttachmentItem item, double seconds)
    {
        if (item == _current && _player is { } player)
        {
            player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
        }
        item.ShowPosition(seconds);
    }

    /// <summary>1×, 1.5×, 2×, then 1× again; for every voice message.</summary>
    public void NextSpeed(AttachmentItem shownOn)
    {
        _speedIndex = (_speedIndex + 1) % Speeds.Length;
        if (_player is { } player)
        {
            player.PlaybackSession.PlaybackRate = Speed;
        }
        shownOn.SpeedChanged();
        if (_current is { } current && current != shownOn)
        {
            current.SpeedChanged();
        }
    }

    /// <summary>Stops what's playing (another chat was opened).</summary>
    public void Stop()
    {
        _timer.Stop();
        _player?.Pause();
        if (_player is not null)
        {
            _player.Source = null;
        }
        _current?.SetVoiceState(playing: false, loading: false);
        _current = null;
    }

    private MediaPlayer CreatePlayer()
    {
        var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Communications, AutoPlay = false };
        player.PlaybackSession.PlaybackStateChanged += (session, _) =>
        {
            var state = session.PlaybackState;
            _queue.TryEnqueue(() =>
            {
                if (_current is not { } item)
                {
                    return;
                }
                var playing = state == MediaPlaybackState.Playing;
                item.SetVoiceState(playing, loading: state is MediaPlaybackState.Opening or MediaPlaybackState.Buffering);
                if (playing)
                {
                    _timer.Start();
                }
                else
                {
                    _timer.Stop();
                    ShowPosition();
                }
            });
        };
        player.PlaybackSession.NaturalDurationChanged += (session, _) =>
        {
            var duration = session.NaturalDuration.TotalSeconds;
            _queue.TryEnqueue(() => _current?.SetDuration(duration));
        };
        player.MediaEnded += (_, _) => _queue.TryEnqueue(() =>
        {
            _timer.Stop();
            _current?.ShowPosition(0);
            _current?.SetVoiceState(playing: false, loading: false);
        });
        player.MediaFailed += (_, args) =>
        {
            var message = args.ErrorMessage;
            _queue.TryEnqueue(() =>
            {
                _timer.Stop();
                _current?.VoiceFailed(message);
                _current = null;
            });
        };
        return player;
    }

    private void ShowPosition()
    {
        if (_current is { } item && _player is { } player)
        {
            item.ShowPosition(player.PlaybackSession.Position.TotalSeconds);
        }
    }
}
