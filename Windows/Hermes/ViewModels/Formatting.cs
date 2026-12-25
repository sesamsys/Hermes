using System.Globalization;
using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>How times and attachments read (App/Util/Formatters.swift, Attachment.Kind.label).</summary>
public static class Formatting
{
    public static DateTime LocalTime(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).LocalDateTime;

    /// <summary>The chat list's time: the time today, the weekday this week, else the date.</summary>
    public static string ListTime(long milliseconds)
    {
        if (milliseconds <= 0)
        {
            return "";
        }
        var time = LocalTime(milliseconds);
        var today = DateTime.Today;
        if (time.Date == today)
        {
            return time.ToString("t", CultureInfo.CurrentCulture);
        }
        if (time.Date == today.AddDays(-1))
        {
            return "Yesterday";
        }
        if (time.Date > today.AddDays(-7))
        {
            return time.ToString("dddd", CultureInfo.CurrentCulture);
        }
        return time.ToString("d", CultureInfo.CurrentCulture);
    }

    /// <summary>A message's time, with the date unless it's today.</summary>
    public static string MessageTime(long milliseconds)
    {
        var time = LocalTime(milliseconds);
        return time.Date == DateTime.Today
            ? time.ToString("t", CultureInfo.CurrentCulture)
            : time.ToString("g", CultureInfo.CurrentCulture);
    }

    /// <summary>When someone read a chat: "Today at 14:05", "Yesterday at 9:10", else the date and time.</summary>
    public static string SeenTime(long milliseconds)
    {
        var time = LocalTime(milliseconds);
        var clock = time.ToString("t", CultureInfo.CurrentCulture);
        return time.Date == DateTime.Today ? "Today at " + clock
            : time.Date == DateTime.Today.AddDays(-1) ? "Yesterday at " + clock
            : time.ToString("g", CultureInfo.CurrentCulture);
    }

    public static string AttachmentLabel(Attachment attachment) => attachment.Kind switch
    {
        "image" => "Photo",
        "gif" => "GIF",
        "video" => "Video",
        "audio" => "Voice Message",
        "sticker" => "Sticker",
        "file" => string.IsNullOrEmpty(attachment.Filename) ? "File" : attachment.Filename!,
        "link" => string.IsNullOrEmpty(attachment.Title) ? attachment.Url ?? "Link" : attachment.Title!,
        "call" => "Call",
        "poll" => "Poll",
        "location" => "Location",
        _ => "Attachment",
    };
}
