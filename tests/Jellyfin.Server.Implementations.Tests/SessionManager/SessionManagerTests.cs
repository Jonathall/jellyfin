using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.SessionManager;

public class SessionManagerTests
{
    [Theory]
    [InlineData("", typeof(ArgumentException))]
    [InlineData(null, typeof(ArgumentNullException))]
    public async Task GetAuthorizationToken_Should_ThrowException(string? deviceId, Type exceptionType)
    {
        await using var sessionManager = new Emby.Server.Implementations.Session.SessionManager(
            NullLogger<Emby.Server.Implementations.Session.SessionManager>.Instance,
            Mock.Of<IEventManager>(),
            Mock.Of<IUserDataManager>(),
            Mock.Of<IServerConfigurationManager>(),
            Mock.Of<ILibraryManager>(),
            Mock.Of<IUserManager>(),
            Mock.Of<IMusicManager>(),
            Mock.Of<IDtoService>(),
            Mock.Of<IImageProcessor>(),
            Mock.Of<IServerApplicationHost>(),
            Mock.Of<IDeviceManager>(),
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<IHostApplicationLifetime>());

        await Assert.ThrowsAsync(exceptionType, () => sessionManager.GetAuthorizationToken(
            new User("test", "default", "default"),
            deviceId,
            "app_name",
            "0.0.0",
            "device_name"));
    }

    [Theory]
    [MemberData(nameof(AuthenticateNewSessionInternal_Exception_TestData))]
    public async Task AuthenticateNewSessionInternal_Should_ThrowException(AuthenticationRequest authenticationRequest, Type exceptionType)
    {
        await using var sessionManager = new Emby.Server.Implementations.Session.SessionManager(
            NullLogger<Emby.Server.Implementations.Session.SessionManager>.Instance,
            Mock.Of<IEventManager>(),
            Mock.Of<IUserDataManager>(),
            Mock.Of<IServerConfigurationManager>(),
            Mock.Of<ILibraryManager>(),
            Mock.Of<IUserManager>(),
            Mock.Of<IMusicManager>(),
            Mock.Of<IDtoService>(),
            Mock.Of<IImageProcessor>(),
            Mock.Of<IServerApplicationHost>(),
            Mock.Of<IDeviceManager>(),
            Mock.Of<IMediaSourceManager>(),
            Mock.Of<IHostApplicationLifetime>());

        await Assert.ThrowsAsync(exceptionType, () => sessionManager.AuthenticateNewSessionInternal(authenticationRequest, false));
    }

    public static TheoryData<AuthenticationRequest, Type> AuthenticateNewSessionInternal_Exception_TestData()
    {
        var data = new TheoryData<AuthenticationRequest, Type>
        {
            {
                new AuthenticationRequest { App = string.Empty, DeviceId = "device_id", DeviceName = "device_name", AppVersion = "app_version" },
                typeof(ArgumentException)
            },
            {
                new AuthenticationRequest { App = null, DeviceId = "device_id", DeviceName = "device_name", AppVersion = "app_version" },
                typeof(ArgumentNullException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = string.Empty, DeviceName = "device_name", AppVersion = "app_version" },
                typeof(ArgumentException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = null, DeviceName = "device_name", AppVersion = "app_version" },
                typeof(ArgumentNullException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = "device_id", DeviceName = string.Empty, AppVersion = "app_version" },
                typeof(ArgumentException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = "device_id", DeviceName = null, AppVersion = "app_version" },
                typeof(ArgumentNullException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = "device_id", DeviceName = "device_name", AppVersion = string.Empty },
                typeof(ArgumentException)
            },
            {
                new AuthenticationRequest { App = "app_name", DeviceId = "device_id", DeviceName = "device_name", AppVersion = null },
                typeof(ArgumentNullException)
            }
        };

        return data;
    }

    [Fact]
    public async Task SendMessageCommand_Should_ThrowSecurityException_WhenControllingAnotherUsersSession()
    {
        var victim = new User("victim", "default", "default");
        var attacker = new User("attacker", "default", "default");
        await using var sessionManager = CreateSessionManager(victim, attacker);

        var victimSession = await LogSessionActivity(sessionManager, victim);
        var attackerSession = await LogSessionActivity(sessionManager, attacker);

        await Assert.ThrowsAsync<SecurityException>(() => sessionManager.SendMessageCommand(
            attackerSession.Id,
            victimSession.Id,
            new MessageCommand { Header = "Custom Message", Text = "test exploit!" },
            CancellationToken.None));
    }

    [Fact]
    public async Task SendMessageCommand_Should_Succeed_WhenAllowedToControlOtherUsers()
    {
        var victim = new User("victim", "default", "default");
        var attacker = new User("controller", "default", "default");
        attacker.SetPermission(PermissionKind.EnableRemoteControlOfOtherUsers, true);
        await using var sessionManager = CreateSessionManager(victim, attacker);

        var victimSession = await LogSessionActivity(sessionManager, victim);
        var controllingSession = await LogSessionActivity(sessionManager, attacker);

        await sessionManager.SendMessageCommand(
            controllingSession.Id,
            victimSession.Id,
            new MessageCommand { Header = "Custom Message", Text = "hello" },
            CancellationToken.None);
    }

    [Fact]
    public async Task LogSessionActivity_Should_NotReuseAnotherUsersSession()
    {
        var victim = new User("victim", "default", "default");
        var attacker = new User("attacker", "default", "default");
        await using var sessionManager = CreateSessionManager(victim, attacker);

        // Client name and device id are attacker controlled, so they must not identify a session on their own.
        var victimSession = await LogSessionActivity(sessionManager, victim);
        var attackerSession = await LogSessionActivity(sessionManager, attacker);

        Assert.NotEqual(victimSession.Id, attackerSession.Id);
        Assert.Equal(victim.Id, victimSession.UserId);
    }

    [Fact]
    public async Task AddAdditionalUser_Should_ThrowSecurityException_WhenAttachingAnotherUser()
    {
        var attacker = new User("attacker", "default", "default");
        var victim = new User("victim", "default", "default");
        await using var sessionManager = CreateSessionManager(victim, attacker);

        var attackerSession = await LogSessionActivity(sessionManager, attacker);

        Assert.Throws<SecurityException>(() => sessionManager.AddAdditionalUser(attackerSession.Id, attackerSession.Id, victim.Id));
    }

    [Fact]
    public async Task AddAdditionalUser_Should_Succeed_WhenCallerIsAdministrator()
    {
        var admin = new User("admin", "default", "default");
        admin.SetPermission(PermissionKind.IsAdministrator, true);
        var guest = new User("guest", "default", "default");
        await using var sessionManager = CreateSessionManager(admin, guest);

        var adminSession = await LogSessionActivity(sessionManager, admin);

        sessionManager.AddAdditionalUser(adminSession.Id, adminSession.Id, guest.Id);

        Assert.Contains(adminSession.AdditionalUsers, i => i.UserId.Equals(guest.Id));
    }

    [Fact]
    public async Task RemoveAdditionalUser_Should_ThrowSecurityException_WhenModifyingAnotherUsersSession()
    {
        var victim = new User("victim", "default", "default");
        var attacker = new User("attacker", "default", "default");
        await using var sessionManager = CreateSessionManager(victim, attacker);

        var victimSession = await LogSessionActivity(sessionManager, victim);
        var attackerSession = await LogSessionActivity(sessionManager, attacker);

        Assert.Throws<SecurityException>(() => sessionManager.RemoveAdditionalUser(attackerSession.Id, victimSession.Id, attacker.Id));
    }

    [Fact]
    public async Task ReportCapabilities_Should_ThrowSecurityException_WhenReportingForAnotherUsersSession()
    {
        var victim = new User("victim", "default", "default");
        var attacker = new User("attacker", "default", "default");
        await using var sessionManager = CreateSessionManager(victim, attacker);

        var victimSession = await LogSessionActivity(sessionManager, victim);
        var attackerSession = await LogSessionActivity(sessionManager, attacker);

        Assert.Throws<SecurityException>(() => sessionManager.ReportCapabilities(attackerSession.Id, victimSession.Id, new ClientCapabilities()));
    }

    [Fact]
    public async Task ReconcileOrphanedLiveStreams_ForceClosesStreamWithNoConsumer()
    {
        var utcNow = new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc);
        var mediaSourceManager = CreateMediaSourceManagerWithOpenStream(
            "live-stream-1",
            CreateLiveStream(utcNow.AddHours(-2), utcNow.AddHours(-2)));
        await using var sessionManager = CreateSessionManager(mediaSourceManager.Object);

        await sessionManager.ReconcileOrphanedLiveStreamsAsync(utcNow);

        mediaSourceManager.Verify(m => m.ForceCloseLiveStream("live-stream-1"), Times.Once);
    }

    [Fact]
    public async Task ReconcileOrphanedLiveStreams_KeepsStreamPlayedBySession()
    {
        var utcNow = new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc);
        var mediaSourceManager = CreateMediaSourceManagerWithOpenStream(
            "live-stream-1",
            CreateLiveStream(utcNow.AddHours(-2), utcNow.AddHours(-2)));
        var user = new User("user", "default", "default");
        await using var sessionManager = CreateSessionManager(mediaSourceManager.Object, user);

        var session = await LogSessionActivity(sessionManager, user);
        session.NowPlayingItem = new BaseItemDto();
        session.PlayState.LiveStreamId = "live-stream-1";

        await sessionManager.ReconcileOrphanedLiveStreamsAsync(utcNow);

        mediaSourceManager.Verify(m => m.ForceCloseLiveStream(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ReconcileOrphanedLiveStreams_KeepsStreamWithinTuneInGracePeriod()
    {
        var utcNow = new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc);
        var mediaSourceManager = CreateMediaSourceManagerWithOpenStream(
            "live-stream-1",
            CreateLiveStream(utcNow.AddSeconds(-30), utcNow.AddSeconds(-30)));
        await using var sessionManager = CreateSessionManager(mediaSourceManager.Object);

        await sessionManager.ReconcileOrphanedLiveStreamsAsync(utcNow);

        mediaSourceManager.Verify(m => m.ForceCloseLiveStream(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ReconcileOrphanedLiveStreams_KeepsStreamWithRecentConsumerActivity()
    {
        var utcNow = new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc);
        var mediaSourceManager = CreateMediaSourceManagerWithOpenStream(
            "live-stream-1",
            CreateLiveStream(utcNow.AddHours(-2), utcNow.AddSeconds(-30)));
        await using var sessionManager = CreateSessionManager(mediaSourceManager.Object);

        await sessionManager.ReconcileOrphanedLiveStreamsAsync(utcNow);

        mediaSourceManager.Verify(m => m.ForceCloseLiveStream(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ReconcileOrphanedLiveStreams_KeepsStreamHeldByRecording()
    {
        var utcNow = new DateTime(2026, 12, 30, 16, 0, 0, DateTimeKind.Utc);
        var liveStream = CreateLiveStream(utcNow.AddHours(-2), utcNow.AddHours(-2));
        liveStream.SetupGet(s => s.RecordingConsumerCount).Returns(1);
        var mediaSourceManager = CreateMediaSourceManagerWithOpenStream("live-stream-1", liveStream);
        await using var sessionManager = CreateSessionManager(mediaSourceManager.Object);

        await sessionManager.ReconcileOrphanedLiveStreamsAsync(utcNow);

        mediaSourceManager.Verify(m => m.ForceCloseLiveStream(It.IsAny<string>()), Times.Never);
    }

    private static Mock<ILiveStream> CreateLiveStream(DateTime dateOpened, DateTime lastConsumerActivityUtc)
    {
        var liveStream = new Mock<ILiveStream>();
        liveStream.SetupGet(s => s.DateOpened).Returns(dateOpened);
        liveStream.SetupGet(s => s.LastConsumerActivityUtc).Returns(lastConsumerActivityUtc);
        liveStream.SetupGet(s => s.ConsumerCount).Returns(1);
        liveStream.SetupGet(s => s.RecordingConsumerCount).Returns(0);
        liveStream.SetupGet(s => s.ChannelId).Returns(Guid.NewGuid());
        return liveStream;
    }

    private static Mock<IMediaSourceManager> CreateMediaSourceManagerWithOpenStream(string liveStreamId, Mock<ILiveStream> liveStream)
    {
        var mediaSourceManager = new Mock<IMediaSourceManager>();
        mediaSourceManager.Setup(m => m.GetOpenLiveStreams())
            .Returns(new Dictionary<string, ILiveStream> { [liveStreamId] = liveStream.Object });
        mediaSourceManager.Setup(m => m.ForceCloseLiveStream(It.IsAny<string>()))
            .Returns(Task.CompletedTask);
        return mediaSourceManager;
    }

    private static Emby.Server.Implementations.Session.SessionManager CreateSessionManager(params User[] users)
        => CreateSessionManager(Mock.Of<IMediaSourceManager>(), users);

    private static Emby.Server.Implementations.Session.SessionManager CreateSessionManager(IMediaSourceManager mediaSourceManager, params User[] users)
    {
        var userManager = new Mock<IUserManager>();
        foreach (var user in users)
        {
            userManager.Setup(i => i.GetUserById(user.Id)).Returns(user);
        }

        return new Emby.Server.Implementations.Session.SessionManager(
            NullLogger<Emby.Server.Implementations.Session.SessionManager>.Instance,
            Mock.Of<IEventManager>(),
            Mock.Of<IUserDataManager>(),
            Mock.Of<IServerConfigurationManager>(),
            Mock.Of<ILibraryManager>(),
            userManager.Object,
            Mock.Of<IMusicManager>(),
            Mock.Of<IDtoService>(),
            Mock.Of<IImageProcessor>(),
            Mock.Of<IServerApplicationHost>(),
            Mock.Of<IDeviceManager>(),
            mediaSourceManager,
            Mock.Of<IHostApplicationLifetime>());
    }

    // All sessions are logged with the same client and device id on purpose, those values are taken
    // from the request headers and are not bound to the access token of the calling user.
    private static Task<SessionInfo> LogSessionActivity(ISessionManager sessionManager, User user)
        => sessionManager.LogSessionActivity("Jellyfin Web", "1.0.0", "victim-tv-01", "device_name", "127.0.0.1", user);
}
