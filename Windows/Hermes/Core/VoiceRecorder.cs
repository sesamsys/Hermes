using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Hermes.Core;

/// <summary>
/// Records a voice message from the default microphone (Windows' MediaCapture) into an .m4a:
/// AAC, mono, 64 kbps, as Messenger's voice messages are, so it's sent as it is. The macOS app
/// has no recording yet. Start, then Finish (the file and its length) or Cancel (deleted).
/// </summary>
public sealed class VoiceRecorder
{
    private readonly MediaCapture _capture;
    private readonly LowLagMediaRecording _recording;
    private readonly Stopwatch _elapsed;
    private bool _done;

    public string Path { get; }

    /// <summary>How long it has been recording.</summary>
    public TimeSpan Elapsed => _elapsed.Elapsed;

    private VoiceRecorder(MediaCapture capture, LowLagMediaRecording recording, string path)
    {
        _capture = capture;
        _recording = recording;
        Path = path;
        _elapsed = Stopwatch.StartNew();
    }

    /// <summary>Starts recording; a <see cref="VoiceRecorderException"/> says why it can't.</summary>
    public static async Task<VoiceRecorder> Start()
    {
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Audio,
                MediaCategory = MediaCategory.Speech,
            });
        }
        catch (UnauthorizedAccessException)
        {
            capture.Dispose();
            throw new VoiceRecorderException(
                "Hermes can't use the microphone. Turn on Settings › Privacy & security › Microphone › Let desktop apps access your microphone, then try again.");
        }
        catch (Exception e) when (e.HResult == NoCaptureDevices)
        {
            capture.Dispose();
            throw new VoiceRecorderException("No microphone was found.");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            capture.Dispose();
            throw new VoiceRecorderException("The microphone couldn't be started: " + e.Message);
        }

        var path = OutgoingMedia.NewVoicePath();
        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(System.IO.Path.GetDirectoryName(path));
            var file = await folder.CreateFileAsync(System.IO.Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
            var profile = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreateAac(44100, 1, 64000);
            var recording = await capture.PrepareLowLagRecordToStorageFileAsync(profile, file);
            await recording.StartAsync();
            return new VoiceRecorder(capture, recording, path);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            capture.Dispose();
            DeleteSlot(path);
            throw new VoiceRecorderException("The recording couldn't be started: " + e.Message);
        }
    }

    /// <summary>Stops, and returns how long the recording is.</summary>
    public async Task<TimeSpan> Finish()
    {
        var length = _elapsed.Elapsed;
        await Stop();
        return length;
    }

    /// <summary>Stops and deletes the recording.</summary>
    public async Task Cancel()
    {
        await Stop();
        DeleteSlot(Path);
    }

    private async Task Stop()
    {
        if (_done)
        {
            return;
        }
        _done = true;
        _elapsed.Stop();
        try
        {
            await _recording.FinishAsync();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // The device went away (unplugged): what was recorded so far is kept.
        }
        finally
        {
            _capture.Dispose();
        }
    }

    private static void DeleteSlot(string path)
    {
        if (System.IO.Path.GetDirectoryName(path) is { } slot)
        {
            AppData.DeleteFolder(slot);
        }
    }

    /// <summary>MF_E_NO_CAPTURE_DEVICES_AVAILABLE: no microphone.</summary>
    private const int NoCaptureDevices = unchecked((int)0xC00D36D5);
}

/// <summary>Why recording couldn't start, said for the user.</summary>
public sealed class VoiceRecorderException(string message) : Exception(message);
