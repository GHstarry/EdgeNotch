using System;
using System.Windows.Media;

namespace EdgeNotch.Services
{
    /// <summary>Immutable view of the current system media session for the UI thread.</summary>
    public sealed class MediaSnapshot
    {
        public bool HasSession { get; init; }
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public bool IsPlaying { get; init; }
        public ImageSource? Thumbnail { get; init; }
        public TimeSpan Position { get; init; }
        public TimeSpan Duration { get; init; }
    }
}
