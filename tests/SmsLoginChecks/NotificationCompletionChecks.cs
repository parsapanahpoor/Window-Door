using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Kavenegar.Core.Models;
using Window.Application.Services.Interfaces;
using Window.Application.Services.Services;
using Window.Application.CQRS.SellerPanel.SellerChequeInfo.Command.AddOrEditSellerChequeInfo;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.MarketInfo;
using Window.Domain.Entities.Notification;
using Window.Domain.ViewModels.Seller.PersonalInfo;

internal static class NotificationCompletionChecks
{
    public static async Task RunAsync(DbContextOptions<WindowDbContext> options)
    {
        var clock = new FrozenClock();
        var sms = new TemplateSms();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"]="true",
            ["SmsNotifications:SellerReviewRequestedAdmin:Template"]="review-test",
            ["SmsNotifications:SubscriptionExpiringSeller:Enabled"]="true",
            ["SmsNotifications:SubscriptionExpiringSeller:Template"]="expiry-test",
            ["SmsNotifications:SubscriptionExpiredSeller:Enabled"]="true",
            ["SmsNotifications:SubscriptionExpiredSeller:Template"]="expired-test"
        }).Build();
        using var provider = new ServiceCollection().AddSingleton(options).AddScoped<WindowDbContext>().BuildServiceProvider();
        SmsNotificationQueue Queue(WindowDbContext db) => new(db,sms,configuration,clock,NullLogger<SmsNotificationQueue>.Instance,provider.GetRequiredService<IServiceScopeFactory>());
        void Check(bool value,string description) { if(!value) throw new InvalidOperationException(description); }
        ulong ownerId, marketId;
        await using(var db=new WindowDbContext(options))
        {
            var owner=new User { Mobile="09100007771",Username="09100007771",Password="!fixture",IsMobileConfirm=true,EmailActivationCode=Guid.NewGuid().ToString("N"),MobileActivationCode="123456" };
            db.Users.Add(owner); await db.SaveChangesAsync(); ownerId=owner.Id;
            var market=new Market { UserId=ownerId,MarketName="completion fixture",MarketPersonalsInfoState=MarketPersonalsInfoState.ActiveMarketAccount };
            db.Market.Add(market); await db.SaveChangesAsync(); marketId=market.Id;
            db.SelersPersonalVideos.Add(new SelersPersonalVideos {UserId=ownerId,Title="Before",Videos="fixture.mp4",BanerImage=""});
            db.MarketChargeInfo.Add(new MarketChargeInfo {MarketId=marketId,UserId=ownerId,StartDate=new DateTime(2026,12,1),EndDate=new DateTime(2026,12,12),CurrentAccountCharge=false});
            await db.SaveChangesAsync();
        }
        Guid? cycle;
        await using(var db=new WindowDbContext(options))
        {
            var handler=new AddOrEditSellerChqueInfoCommandHandler(db,Queue(db));
            Check(await handler.Handle(new(){SellerUserId=ownerId,CountOfCheque=2,SellerMaximumDays=30,HasLimitation=true},default),"Cheque write succeeds");
            var market=await db.Market.SingleAsync(m=>m.Id==marketId); cycle=market.ReviewCycleId;
            Check(cycle!=null && market.MarketPersonalsInfoState==MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,"Cheque write starts review atomically");
        }
        await using(var db=new WindowDbContext(options))
        {
            var before=await db.SmsNotificationOutbox.CountAsync();
            await new AddOrEditSellerChqueInfoCommandHandler(db,Queue(db)).Handle(new(){SellerUserId=ownerId,CountOfCheque=2,SellerMaximumDays=30,HasLimitation=true},default);
            Check(await db.SmsNotificationOutbox.CountAsync()==before,"Unchanged cheque does not create a message");
            var video=await db.SelersPersonalVideos.SingleAsync(v=>v.UserId==ownerId);
            var service=new SellerPersonalVideoService(null!,db,Queue(db));
            Check(await service.EditSellerPersonalVideo(ownerId,new(){Id=video.Id,Title="After",AttachmentFileName=video.Videos},null),"Video real service saves title");
            Check((await db.Market.SingleAsync(m=>m.Id==marketId)).ReviewCycleId==cycle && await db.SmsNotificationOutbox.CountAsync()==before,"Video edit reuses cheque review cycle");
        }
        await using(var db=new WindowDbContext(options))
        {
            var market=await db.Market.SingleAsync(m=>m.Id==marketId);market.MarketPersonalsInfoState=MarketPersonalsInfoState.ActiveMarketAccount;await db.SaveChangesAsync();
        }
        var fail=new FailOutboxSaveInterceptor();
        var failingOptions=new DbContextOptionsBuilder<WindowDbContext>(options).AddInterceptors(fail).Options;
        await using(var db=new WindowDbContext(failingOptions))
        {
            try { await new AddOrEditSellerChqueInfoCommandHandler(db,Queue(db)).Handle(new(){SellerUserId=ownerId,CountOfCheque=9,SellerMaximumDays=30,HasLimitation=true},default);throw new Exception("Expected injected cheque failure"); }
            catch(InvalidOperationException) when(fail.Executed) { }
        }
        var videoFailure = new FailOutboxSaveInterceptor();
        var videoFailureOptions = new DbContextOptionsBuilder<WindowDbContext>(options).AddInterceptors(videoFailure).Options;
        await using(var db = new WindowDbContext(videoFailureOptions))
        {
            var video = await db.SelersPersonalVideos.SingleAsync(v => v.UserId == ownerId);
            try
            {
                await new SellerPersonalVideoService(null!, db, Queue(db)).EditSellerPersonalVideo(ownerId,
                    new() { Id=video.Id,Title="Must roll back",AttachmentFileName=video.Videos }, null);
                throw new Exception("Expected injected video failure");
            }
            catch(InvalidOperationException) when(videoFailure.Executed) { }
        }
        await using(var db=new WindowDbContext(options))
        {
            Check((await db.SellerChequeInfos.SingleAsync(c=>c.SellerUserId==ownerId)).CountOfCheque==2,"Cheque data rolls back with outbox");
            Check((await db.Market.SingleAsync(m=>m.Id==marketId)).MarketPersonalsInfoState==MarketPersonalsInfoState.ActiveMarketAccount,"Cheque review state rolls back");
            Check((await db.SelersPersonalVideos.SingleAsync(v=>v.UserId==ownerId)).Title=="After", "Video title rolls back with outbox failure");
            var service=new SubscriptionReminderService(db,Queue(db),clock);
            Check(await service.EnqueueTodayAsync()>0,"Due subscription reminders are queued after Tehran 08:00");
            var key=$"SubscriptionReminder:{marketId}:2026-12-10";
            Check(await db.SmsNotificationOutbox.CountAsync(r=>r.EventKey==key)==1,"One daily reminder per store");
            await service.EnqueueTodayAsync();
            Check(await db.SmsNotificationOutbox.CountAsync(r=>r.EventKey==key)==1,"Daily retry is idempotent");
            db.MarketChargeInfo.Add(new MarketChargeInfo {MarketId=marketId,UserId=ownerId,StartDate=new DateTime(2026,12,12),EndDate=new DateTime(2027,1,12)});await db.SaveChangesAsync();
            await Queue(db).DispatchAsync("renewal-check",1000);
            Check((await db.SmsNotificationOutbox.AsNoTracking().SingleAsync(r=>r.EventKey==key)).Status==SmsNotificationStatus.Skipped,"Renewal before send skips stale reminder");
        }
        clock.Now = new DateTimeOffset(2026,12,11,8,30,0,TimeSpan.Zero);
        await using(var db = new WindowDbContext(options))
        {
            await db.MarketChargeInfo.Where(c=>c.MarketId==marketId && c.StartDate==new DateTime(2026,12,12)).ExecuteDeleteAsync();
            await db.MarketChargeInfo.Where(c=>c.MarketId==marketId).ExecuteUpdateAsync(setters=>setters.SetProperty(c=>c.EndDate,new DateTime(2026,12,9)));
            db.MarketChargeInfo.Add(new MarketChargeInfo {MarketId=marketId,UserId=ownerId,StartDate=new DateTime(2026,12,20),EndDate=new DateTime(2027,1,20)});
            await db.SaveChangesAsync();
            var service = new SubscriptionReminderService(db,Queue(db),clock);
            var eligible = await service.GetEligibleAsync(marketId);
            Check(eligible?.Kind==SmsNotificationKind.SubscriptionExpiredSeller && eligible.Days==2,"A disconnected future period does not hide an expired subscription");
            await service.EnqueueTodayAsync();
            await Queue(db).DispatchAsync("expired-check",1000);
            Check(await db.SmsNotificationOutbox.AsNoTracking().AnyAsync(r=>r.EventKey==$"SubscriptionReminder:{marketId}:2026-12-11" && r.Status==SmsNotificationStatus.Sent && r.Token2=="2"),"Expired renewal reminder is accepted with days past");
        }
        clock.Now = new DateTimeOffset(2026,12,10,4,29,0,TimeSpan.Zero);
        await using(var db = new WindowDbContext(options))
            Check(await new SubscriptionReminderService(db,Queue(db),clock).EnqueueTodayAsync()==0,"No reminder job runs before Tehran 08:00");
        var videoFiles = Path.Combine(Path.GetTempPath(), "panjerehyab-video-test-" + Guid.NewGuid().ToString("N"));
        var main = Path.Combine(videoFiles,"main") + Path.DirectorySeparatorChar;
        var thumb = Path.Combine(videoFiles,"thumb") + Path.DirectorySeparatorChar;
        var oldMain = Environment.GetEnvironmentVariable("WINDOW_SELLER_VIDEO_IMAGE_PATH");
        var oldThumb = Environment.GetEnvironmentVariable("WINDOW_SELLER_VIDEO_THUMB_PATH");
        Directory.CreateDirectory(main); Directory.CreateDirectory(thumb);
        Environment.SetEnvironmentVariable("WINDOW_SELLER_VIDEO_IMAGE_PATH",main);
        Environment.SetEnvironmentVariable("WINDOW_SELLER_VIDEO_THUMB_PATH",thumb);
        using var imageStream = new MemoryStream();
        using(var bitmap = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(320,240))
            bitmap.Save(imageStream, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        Microsoft.AspNetCore.Http.IFormFile Image()
        {
            imageStream.Position=0;
            return new Microsoft.AspNetCore.Http.FormFile(imageStream,0,imageStream.Length,"Image","fixture.png") { Headers=new Microsoft.AspNetCore.Http.HeaderDictionary(),ContentType="image/png" };
        }
        try
        {
            string previousImage;
            ulong videoId;
            await using(var db = new WindowDbContext(options))
            {
                var video=await db.SelersPersonalVideos.SingleAsync(v=>v.UserId==ownerId); videoId=video.Id;
                Check(await new SellerPersonalVideoService(null!,db,Queue(db)).EditSellerPersonalVideo(ownerId,new(){Id=videoId,Title="Image baseline",AttachmentFileName=video.Videos},Image()),"Video image baseline saves");
                previousImage=video.BanerImage;
                var market=await db.Market.SingleAsync(m=>m.Id==marketId);market.MarketPersonalsInfoState=MarketPersonalsInfoState.ActiveMarketAccount;await db.SaveChangesAsync();
            }
            var imageFailure=new FailOutboxSaveInterceptor();
            await using(var db=new WindowDbContext(new DbContextOptionsBuilder<WindowDbContext>(options).AddInterceptors(imageFailure).Options))
            {
                try
                {
                    await new SellerPersonalVideoService(null!,db,Queue(db)).EditSellerPersonalVideo(ownerId,new(){Id=videoId,Title="Image failure",AttachmentFileName="fixture.mp4"},Image());
                    throw new Exception("Expected video image outbox failure");
                }
                catch(InvalidOperationException) when(imageFailure.Executed) { }
            }
            await using(var db=new WindowDbContext(options))
            {
                var video=await db.SelersPersonalVideos.SingleAsync(v=>v.Id==videoId);
                Check(video.BanerImage==previousImage && File.Exists(Path.Combine(main,previousImage)) && File.Exists(Path.Combine(thumb,previousImage)),"Video image failure preserves previous image and thumbnail");
                Check(Directory.GetFiles(main).Length==1 && Directory.GetFiles(thumb).Length==1,"Failed video image attempt leaves no orphan");
                Check(await new SellerPersonalVideoService(null!,db,Queue(db)).EditSellerPersonalVideo(ownerId,new(){Id=videoId,Title="Image retry",AttachmentFileName="fixture.mp4"},Image()),"Video image retry succeeds");
                Check(File.Exists(Path.Combine(main,video.BanerImage)) && !File.Exists(Path.Combine(main,previousImage)),"Video previous image is replaced after successful commit");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("WINDOW_SELLER_VIDEO_IMAGE_PATH",oldMain);
            Environment.SetEnvironmentVariable("WINDOW_SELLER_VIDEO_THUMB_PATH",oldThumb);
            Directory.Delete(videoFiles,true);
        }
        var noon=new DateTime(2026,12,10,12,0,0);
        Check(SubscriptionReminderService.Evaluate(noon.AddDays(3),noon)==null,"Three days before expiry is excluded");
        Check(SubscriptionReminderService.Evaluate(noon.AddDays(-4),noon)==null,"Fourth day after expiry is excluded");
        Check(SubscriptionReminderService.Evaluate(noon.AddDays(-3),noon)?.Days==3,"Third day after expiry is included");
        Check(SubscriptionReminderService.Evaluate(new DateTime(2027,1,1),new DateTime(2026,12,30))?.Days==2,"Reminder crosses year boundary");
        Check(SubscriptionReminderService.Evaluate(new DateTime(2028,3,1),new DateTime(2028,2,28))?.Days==2,"Reminder includes leap day");
        var runner = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory=Path.GetFullPath("Window.Web"),
            RedirectStandardOutput=true,
            RedirectStandardError=true,
            UseShellExecute=false,
            CreateNoWindow=true
        };
        runner.ArgumentList.Add(Path.GetFullPath("Window.Web/bin/Release/net8.0/Window.Web.dll"));
        runner.ArgumentList.Add("--notifications-once=true");
        await using(var runnerDb=new WindowDbContext(options))
            runner.Environment["ConnectionStrings__WindowConnection"] = runnerDb.Database.GetConnectionString();
        runner.Environment["ASPNETCORE_ENVIRONMENT"]="Production";
        runner.Environment["kavenegar__recoveryApiKey"]="offline-fixture";
        foreach(var kind in Enum.GetNames<SmsNotificationKind>()) runner.Environment[$"SmsNotifications__{kind}__Enabled"]="false";
        using(var process=System.Diagnostics.Process.Start(runner) ?? throw new InvalidOperationException("Runner did not start"))
        {
            var output=process.StandardOutput.ReadToEndAsync();
            var error=process.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch { process.Kill(entireProcessTree:true); throw; }
            Check(process.ExitCode==0,$"Standalone scheduler runner exits successfully: {await error} {await output}");
        }
        Console.WriteLine("PASS: atomic cheque/video review, unchanged edits, outbox rollback, Tehran reminder boundaries, idempotency and renewal recheck.");
    }
    private sealed class FrozenClock:TimeProvider { public DateTimeOffset Now {get;set;} = new(2026,12,10,8,30,0,TimeSpan.Zero); public override DateTimeOffset GetUtcNow()=>Now; }
    private sealed class TemplateSms:ISMSService
    {
        public Task<SendResult?> SendLookupSMS(string receptor,string token,string? token2,string? token3,string template)=>Task.FromResult<SendResult?>(new SendResult {Messageid=123,Status=1});
        public Task<SendResult?> SendSimpleSMS(string receptor,string message)=>throw new InvalidOperationException("Simple SMS is forbidden.");
    }
}

