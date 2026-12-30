#nullable disable

#pragma warning disable CA1711, CS1591

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Dto;

namespace MediaBrowser.Controller.Library
{
    public interface ILiveStream : IDisposable
    {
        int ConsumerCount { get; set; }

        string OriginalStreamId { get; set; }

        string TunerHostId { get; }

        bool EnableStreamSharing { get; }

        MediaSourceInfo MediaSource { get; set; }

        string UniqueId { get; }

        /// <summary>
        /// Gets or sets the channel id for live tv streams.
        /// </summary>
        Guid ChannelId { get; set; }

        /// <summary>
        /// Gets the time the stream was opened.
        /// </summary>
        DateTime DateOpened { get; }

        /// <summary>
        /// Gets the last time a consumer actually consumed this stream
        /// (connected to it or read from it). Used to detect streams that
        /// are still pulling from the tuner although nobody is watching.
        /// </summary>
        DateTime LastConsumerActivityUtc { get; }

        /// <summary>
        /// Gets or sets the number of active recordings holding this stream.
        /// A recording consumes the stream without a playing session, so
        /// orphan cleanup must never close a stream while this is non-zero.
        /// </summary>
        int RecordingConsumerCount { get; set; }

        /// <summary>
        /// Records that a consumer is actively consuming this stream.
        /// </summary>
        void NoteConsumerActivity();

        Task Open(CancellationToken openCancellationToken);

        Task Close();

        Stream GetStream();
    }
}
