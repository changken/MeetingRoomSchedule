using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;

namespace IntegrationTests.Bookings;

public sealed class NoShowReleaseWorkerTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Start = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public void 排程已註冊為HostedService()
    {
        _factory.Services.GetServices<IHostedService>().OfType<NoShowReleaseWorker>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task 排程單次執行會釋放所有Room已逾時的Booking()
    {
        (Guid roomA, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        (Guid roomB, _) = await _factory.CreateRoomAndEmployeeAsync();
        Guid bookingA = await _factory.InsertBookingAsync(roomA, organizerId, Start, Start.AddHours(1), BookingStatus.Confirmed);
        Guid bookingB = await _factory.InsertBookingAsync(roomB, organizerId, Start, Start.AddHours(1), BookingStatus.Confirmed);
        _factory.Clock.SetUtcNow(Start.AddMinutes(15));
        NoShowReleaseWorker worker = _factory.Services.GetServices<IHostedService>().OfType<NoShowReleaseWorker>().Single();

        await worker.RunOnceAsync(CancellationToken.None);

        (await GetStatusAsync(bookingA)).ShouldBe(BookingStatus.Released);
        (await GetStatusAsync(bookingB)).ShouldBe(BookingStatus.Released);
    }

    [Fact]
    public async Task 單次執行失敗時只記錄錯誤_不會拋出例外()
    {
        using var worker = new NoShowReleaseWorker(new ThrowingScopeFactory(), NullLogger<NoShowReleaseWorker>.Instance);

        await Should.NotThrowAsync(() => worker.RunOnceAsync(CancellationToken.None));
    }

    private async Task<BookingStatus> GetStatusAsync(Guid id)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await dbContext.Set<Booking>().AsNoTracking().SingleAsync(b => b.Id == id)).Status;
    }

    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("模擬失敗");
    }
}
