using Microsoft.AspNetCore.Http;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using System.Collections.Concurrent;
using CRM.Data.Repository;
using Microsoft.Extensions.Configuration;
using Window.Domain.ViewModels.Account;
using Kavenegar.Core.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Window.Application.Security;
using Window.Application.Services;
using Window.Application.Services.Interfaces;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Location;
using Window.Domain.Entities.Market;
using Window.Domain.Entities.Notification;
using Window.Domain.ViewModels.Seller.PersonalInfo;
using Window.Domain.ViewModels.User.Authentication;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Window.Application.Services.Services;

var nationalCodeFixture = new AddSellerPersonalInfoViewModel { NationalCode = "۰۱۲٣۴۵٦۷۸۹" };
Check(nationalCodeFixture.NationalCode == "0123456789" && Window.Domain.Validation.NationalCodeText.IsValid(nationalCodeFixture.NationalCode),
    "NationalCode normalizes Persian/Arabic digits and preserves a leading zero");
Check(Window.Domain.Validation.NationalCodeText.IsValid("9876543210"),
    "NationalCode accepts ten-digit codes beyond Int32.MaxValue");
foreach (var invalid in new[] { "", "123456789", "12345678901", "12345x7890", "+123456789", "12345 7890", "0000000000" })
    Check(!Window.Domain.Validation.NationalCodeText.IsValid(invalid), "NationalCode rejects invalid input syntax");

var modeArg = args.Skip(1).FirstOrDefault();
if (modeArg is not null
    && !string.Equals(modeArg, "db-only", StringComparison.OrdinalIgnoreCase)
    && !string.Equals(modeArg, "full", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"Unknown mode '{modeArg}'. Use 'full' or 'db-only'.");
    Environment.Exit(2);
}

var dbOnly = string.Equals(modeArg, "db-only", StringComparison.OrdinalIgnoreCase);
Console.WriteLine(dbOnly ? "MODE: db-only" : "MODE: full");

var sellerFilesRoot = Path.Combine(Path.GetTempPath(), "panjerehyab-seller-files-" + Guid.NewGuid().ToString("N"));
var sellerMainPath = Path.Combine(sellerFilesRoot, "main") + Path.DirectorySeparatorChar;
var sellerThumbPath = Path.Combine(sellerFilesRoot, "thumb") + Path.DirectorySeparatorChar;
var previousSellerMain = Environment.GetEnvironmentVariable("WINDOW_SELLER_INFO_PATH");
var previousSellerPrivate = Environment.GetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH");
Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", Path.Combine(sellerFilesRoot, "private"));
var previousSellerThumb = Environment.GetEnvironmentVariable("WINDOW_SELLER_INFO_THUMB_PATH");
Directory.CreateDirectory(sellerMainPath);
Directory.CreateDirectory(sellerThumbPath);
Environment.SetEnvironmentVariable("WINDOW_SELLER_INFO_PATH", sellerMainPath);
Environment.SetEnvironmentVariable("WINDOW_SELLER_INFO_THUMB_PATH", sellerThumbPath);
var server = args.FirstOrDefault() ?? @"localhost\MSSQLSERVER2022";
if (server is not (@"localhost\MSSQLSERVER2022" or @"(localdb)\MSSQLLocalDB"))
    throw new ArgumentException("Use a supported local SQL Server instance for these checks.");

var connection = new SqlConnectionStringBuilder
{
    DataSource = server,
    InitialCatalog = "Panjerehyab_SmsLoginTest_" + Guid.NewGuid().ToString("N"),
    IntegratedSecurity = true,
    TrustServerCertificate = true
}.ConnectionString;
var options = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(connection).Options;
var clock = new TestClock();
var sender = new OfflineSms();
var protector = new EphemeralDataProtectionProvider();
await using var fixture = new WindowDbContext(options);

try
{
    await fixture.Database.EnsureCreatedAsync();

    var summaryConnection = new SqlConnectionStringBuilder
    {
        DataSource = server,
        InitialCatalog = "Panjerehyab_SellerStatusTest_" + Guid.NewGuid().ToString("N"),
        IntegratedSecurity = true,
        TrustServerCertificate = true
    }.ConnectionString;
    var summaryOptions = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(summaryConnection).Options;
    await using (var summaryDb = new WindowDbContext(summaryOptions))
    {
        await summaryDb.Database.EnsureCreatedAsync();
        try
        {
            var summaryPassword = PasswordHelper.EncodePasswordMd5("fixture-password");
            var summaryOwner = CreateUser("09100000091", summaryPassword, confirmed: true);
            var summaryEmployee = CreateUser("09100000092", summaryPassword, confirmed: true);
            summaryDb.Users.AddRange(summaryOwner, summaryEmployee);
            await summaryDb.SaveChangesAsync();

            var summaryMarket = new Market
            {
                UserId = summaryOwner.Id,
                MarketName = "summary-fixture",
                MarketPersonalsInfoState = MarketPersonalsInfoState.ActiveMarketAccount,
                ActivationTariff = 1000
            };
            summaryDb.Market.Add(summaryMarket);
            await summaryDb.SaveChangesAsync();
            summaryDb.MarketUser.AddRange(
                new MarketUsers { UserId = summaryOwner.Id, MarketId = summaryMarket.Id, RoleId = 4 },
                new MarketUsers { UserId = summaryEmployee.Id, MarketId = summaryMarket.Id, RoleId = 4 });

            var summaryNow = DateTime.Now;
            var summaryCharge = new MarketChargeInfo
            {
                MarketId = summaryMarket.Id,
                UserId = summaryOwner.Id,
                StartDate = summaryNow.AddDays(-10),
                EndDate = summaryNow.AddDays(10),
                Price = 1000,
                CurrentAccountCharge = true
            };
            summaryDb.MarketChargeInfo.Add(summaryCharge);
            await summaryDb.SaveChangesAsync();

            var summaryService = new SellerService(summaryDb, null!, null!, null!, null);
            var validSummary = await summaryService.GetSellerStatusSummaryAsync(summaryOwner.Id);
            Check(validSummary is { Kind: SellerStatusKind.Active } && validSummary.EndDate == summaryCharge.EndDate,
                "real summary reads a valid active subscription");
            Check(await summaryService.GetSellerStatusSummaryAsync(summaryEmployee.Id) is null,
                "real summary hides owner data from an employee");

            summaryCharge.EndDate = summaryNow.AddDays(-1);
            await summaryDb.SaveChangesAsync();
            var previousMarketState = summaryMarket.MarketPersonalsInfoState;
            var previousChargeState = summaryCharge.CurrentAccountCharge;
            var expiredSummary = await summaryService.GetSellerStatusSummaryAsync(summaryOwner.Id);
            Check(expiredSummary is { Kind: SellerStatusKind.Inactive }
                && expiredSummary.Link?.Action == "MarketChargeInformation",
                "real summary reads an expired subscription as inactive with renewal information");

            await using var verifyDb = new WindowDbContext(summaryOptions);
            var storedMarket = await verifyDb.Market.AsNoTracking().SingleAsync(item => item.Id == summaryMarket.Id);
            var storedCharge = await verifyDb.MarketChargeInfo.AsNoTracking().SingleAsync(item => item.Id == summaryCharge.Id);
            Check(storedMarket.MarketPersonalsInfoState == previousMarketState && storedCharge.CurrentAccountCharge == previousChargeState,
                "reading the summary does not normalize or modify market and charge state");

            // ACC-01: use the real service and SQL Server, not a mocked subscription result.
            var contract = new Window.Domain.Entities.Contract.RequestForContract
            {
                UserId = summaryEmployee.Id, SellerId = summaryOwner.Id,
                RequestForContractType = Window.Domain.Enums.RequestForContract.RequestForContractType.Waiting
            };
            summaryDb.RequestForContracts.Add(contract);
            await summaryDb.SaveChangesAsync();
            var contracts = new ContractService(summaryDb);
            Check(await contracts.AcceptRequestFromSeller(contract.Id, summaryOwner.Id) == ContractAcceptanceResult.SubscriptionRequired,
                "ACC-01 expired coverage blocks acceptance even with stale active market status");
            Check((await verifyDb.RequestForContracts.AsNoTracking().SingleAsync(x => x.Id == contract.Id)).RequestForContractType
                == Window.Domain.Enums.RequestForContract.RequestForContractType.Waiting,
                "ACC-01 blocked acceptance leaves persisted contract unchanged");
            summaryCharge.StartDate = summaryNow.AddDays(1);
            summaryCharge.EndDate = summaryNow.AddDays(31);
            await summaryDb.SaveChangesAsync();
            Check(await contracts.AcceptRequestFromSeller(contract.Id, summaryOwner.Id) == ContractAcceptanceResult.SubscriptionRequired,
                "ACC-01 future coverage does not permit acceptance");
            summaryCharge.StartDate = summaryNow.AddDays(-1);
            summaryCharge.EndDate = summaryNow.AddDays(29);
            await summaryDb.SaveChangesAsync();
            Check(await contracts.AcceptRequestFromSeller(contract.Id, summaryOwner.Id) == ContractAcceptanceResult.Accepted,
                "ACC-01 renewed coverage permits existing request acceptance");
            Check((await verifyDb.RequestForContracts.AsNoTracking().SingleAsync(x => x.Id == contract.Id)).RequestForContractType
                == Window.Domain.Enums.RequestForContract.RequestForContractType.Accepted,
                "ACC-01 acceptance is persisted");
            Check(await contracts.AcceptRequestFromSeller(contract.Id, summaryOwner.Id) == ContractAcceptanceResult.Failed,
                "ACC-01 repeated acceptance is rejected");
            summaryDb.RequestForContracts.Remove(contract);
            summaryCharge.StartDate = summaryNow.AddDays(-10);
            summaryCharge.EndDate = summaryNow.AddDays(-1);
            await summaryDb.SaveChangesAsync();

            var summaryCountry = new State { Title = "کشور آزمایشی", UniqueName = "summary-country-" + Guid.NewGuid().ToString("N") };
            summaryDb.States.Add(summaryCountry);
            await summaryDb.SaveChangesAsync();
            var summaryState = new State
            {
                Title = "استان آزمایشی",
                UniqueName = "summary-state-" + Guid.NewGuid().ToString("N"),
                ParentId = summaryCountry.Id
            };
            summaryDb.States.Add(summaryState);
            await summaryDb.SaveChangesAsync();
            var summaryCity = new State
            {
                Title = "شهر آزمایشی",
                UniqueName = "summary-city-" + Guid.NewGuid().ToString("N"),
                ParentId = summaryState.Id
            };
            summaryDb.States.Add(summaryCity);
            await summaryDb.SaveChangesAsync();

            var summaryProfile = new MarketPersonalInfo
            {
                UserId = summaryOwner.Id,
                MarketId = summaryMarket.Id,
                NationalCode = "1234567890",
                CompanyName = "نمونهٔ پروندهٔ ذخیره‌شده",
                Resume = "رزومهٔ ذخیره‌شده",
                PeriodTimesOfWork = "۸ تا ۱۶",
                WorkAddress = "آدرس ذخیره‌شده",
                CountryId = summaryCountry.Id,
                StateId = summaryState.Id,
                CityId = summaryCity.Id,
                PhotoOfBusinessLicense = "license.jpg",
                PhotoOfNationalCode = "national.jpg",
                CompanyLogo = "logo.jpg",
                MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            summaryDb.MarketPersonalInfo.Add(summaryProfile);
            await summaryDb.SaveChangesAsync();

            var ownerProfile = await summaryService.FillOwnerPersonalInfoViewModel(summaryOwner.Id);
            Check(ownerProfile is { CompanyName: "نمونهٔ پروندهٔ ذخیره‌شده" }
                && ownerProfile.NationalCode == "1234567890"
                && ownerProfile.PhotoOfNationalCode == "national.jpg"
                && ownerProfile.MarketLinks.Count == 0
                && ownerProfile.MarketWorkSamples.Count == 0,
                "owner can read the saved profile with documents and no optional sections");
            Check(await summaryService.FillOwnerPersonalInfoViewModel(summaryEmployee.Id) is null,
                "owner-scoped profile read rejects an employee");
            Check(await summaryService.FillListOfPersonalInfoViewModel(summaryOwner.Id) is null,
                "the legacy read keeps its filter for other consumers");

            var storedOwnerMarket = await verifyDb.Market.AsNoTracking().SingleAsync(item => item.Id == summaryMarket.Id);
            var storedOwnerProfile = await verifyDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.Id == summaryProfile.Id);
            Check(storedOwnerMarket.MarketPersonalsInfoState == MarketPersonalsInfoState.ActiveMarketAccount
                && storedOwnerProfile.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                && await verifyDb.SmsNotificationOutbox.CountAsync() == 0,
                "owner profile read does not change state or create a review notification");

            summaryMarket.MarketPersonalsInfoState = MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller;
            await summaryDb.SaveChangesAsync();

            Check(await summaryService.AddSellerLinksFromSeller(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksViewModel
                {
                    UserId = summaryOwner.Id,
                    LinkTitle = "لینک پیش‌نویس",
                    LinkValue = "https://example.test/draft"
                }) == Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksResult.Success,
                "an optional link can be saved for a draft profile");
            Check(await summaryService.AddSellerWorkSampleInModal(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerWorkSampleViewModel
                {
                    UserId = summaryOwner.Id,
                    WorkSampleTitle = "نمونهٔ پیش‌نویس",
                    WorkSampleImage = "draft-sample.jpg"
                }), "an optional work sample can be saved for a draft profile");
            await using (var optionalDb = new WindowDbContext(summaryOptions))
            {
                var optionalMarket = await optionalDb.Market.AsNoTracking().SingleAsync(item => item.Id == summaryMarket.Id);
                var optionalProfile = await optionalDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.Id == summaryProfile.Id);
                Check(optionalMarket.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && optionalProfile.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && optionalMarket.ReviewCycleId is null
                    && await optionalDb.SmsNotificationOutbox.CountAsync() == 0,
                    "optional link/work-sample saves do not queue review or create notifications");
            }

            var editModel = new ListOfPersonalInfoViewModel
            {
                NationalCode = "1234567890",
                CompanyName = "نمونهٔ پروندهٔ ویرایش‌شده",
                PeriodTimesOfWork = "۸ تا ۱۶",
                Resume = "رزومهٔ ذخیره‌شده",
                WorkAddress = "آدرس ذخیره‌شده",
                SellerType = summaryProfile.SellerType,
                CountryId = summaryCountry.Id,
                StateId = summaryState.Id,
                CityId = summaryCity.Id
            };
            var updateResult = await summaryService.UpdateSellerPersonalInfoFromSellerPanel(editModel, summaryOwner.Id);
            Check(updateResult == UpdateSellerPersonalInfoResul.Success,
                "owner can save the existing profile without selecting replacement documents");
            await using (var afterEditDb = new WindowDbContext(summaryOptions))
            {
                var editedProfile = await afterEditDb.MarketPersonalInfo.AsNoTracking()
                    .SingleAsync(item => item.Id == summaryProfile.Id);
                var editedMarket = await afterEditDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == summaryMarket.Id);
                Check(editedProfile.CompanyName == "نمونهٔ پروندهٔ ویرایش‌شده"
                    && editedProfile.PhotoOfBusinessLicense == "license.jpg"
                    && editedProfile.PhotoOfNationalCode == "national.jpg"
                    && editedProfile.CompanyLogo == "logo.jpg",
                    "edit without replacement keeps the existing document names");
                Check(editedProfile.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && editedMarket.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && editedMarket.ReviewCycleId is null,
                    "saving the draft does not enter review or create a cycle");
            }

            Check(await summaryService.UpdateSellerPersonalInfoFromSellerPanel(editModel, summaryOwner.Id, submitForReview: true)
                == UpdateSellerPersonalInfoResul.Success,
                "explicit submission from the saved profile succeeds");
            Guid? submittedCycle;
            DateTime? submittedAt;
            await using (var submittedDb = new WindowDbContext(summaryOptions))
            {
                var submittedProfile = await submittedDb.MarketPersonalInfo.AsNoTracking()
                    .SingleAsync(item => item.Id == summaryProfile.Id);
                var submittedMarket = await submittedDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == summaryMarket.Id);
                submittedCycle = submittedMarket.ReviewCycleId;
                submittedAt = submittedMarket.ReviewSubmittedAtUtc;
                Check(submittedProfile.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && submittedMarket.MarketPersonalsInfoState == MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "explicit submission moves both states to review");
                Check(submittedCycle is not null && submittedAt is not null,
                    "explicit submission stores a cycle and a real submission time");
            }

            var employeeSubmitResult = await summaryService.UpdateSellerPersonalInfoFromSellerPanel(editModel, summaryEmployee.Id, submitForReview: true);
            Check(employeeSubmitResult != UpdateSellerPersonalInfoResul.Success,
                "an employee cannot submit the owner's profile");
            var submittedSummary = await summaryService.GetSellerStatusSummaryAsync(summaryOwner.Id);
            Check(submittedSummary is { Kind: SellerStatusKind.InReview }
                && submittedSummary.SubmittedAt == submittedAt,
                "dashboard summary exposes the review state and the actual submission time");

            Check(await summaryService.UpdateSellerPersonalInfoFromSellerPanel(editModel, summaryOwner.Id, submitForReview: true)
                == UpdateSellerPersonalInfoResul.Success,
                "a repeated explicit submission is idempotent");
            await using (var repeatedDb = new WindowDbContext(summaryOptions))
            {
                var repeatedMarket = await repeatedDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == summaryMarket.Id);
                Check(repeatedMarket.ReviewCycleId == submittedCycle && repeatedMarket.ReviewSubmittedAtUtc == submittedAt,
                    "a repeated submission in the same cycle keeps the cycle and time unchanged");
            }
        }
        finally
        {
            await summaryDb.Database.EnsureDeletedAsync();
        }
    }
    Console.WriteLine("PASS: real seller status summary reads valid, expired and employee access without mutation.");
    Console.WriteLine("PASS: owner can read and edit the saved profile without optional sections; employee access stays blocked.");
    Console.WriteLine("PASS: saving without replacement keeps document names; only explicit submission enters review and stores its time.");

    var legacyPassword = PasswordHelper.EncodePasswordMd5("fixture-password");
    const string adminPhone = "09100000011";
    const string blockedPhone = "09100000012";
    const string unverifiedPhone = "09100000013";
    const string deletedPhone = "09100000014";
    const string disputedPhone = "09100000015";
    const string disputedAlias = "+۹۸ ۹۱۰-۰۰۰-۰۰۱۵";
    const string newlyDisputedPhone = "09100000016";
    var admin = CreateUser("+۹۸ ۹۱۰-۰۰۰-۰۰۱۱", legacyPassword, confirmed: true);
    admin.IsAdmin = true;
    var blocked = CreateUser(blockedPhone, legacyPassword, confirmed: true);
    blocked.IsBan = true;
    var deleted = CreateUser(deletedPhone, legacyPassword, confirmed: true);
    deleted.IsDelete = true;
    fixture.Users.AddRange(admin, blocked, deleted, CreateUser(unverifiedPhone, legacyPassword, confirmed: false));
    fixture.Users.AddRange(CreateUser(disputedPhone, legacyPassword, true), CreateUser("09100000018", legacyPassword, true));
    await fixture.SaveChangesAsync();

    await fixture.Database.ExecuteSqlRawAsync("""
        DROP TABLE dbo.SmsLoginChallenges;
        DROP INDEX IX_Users_MobileLoginKey ON dbo.Users;
        DROP INDEX IX_Users_MobileLoginKey_SmsLoginExcluded ON dbo.Users;
        ALTER TABLE dbo.Users DROP COLUMN MobileLoginKey;
        DECLARE @constraint sysname = (
            SELECT dc.name FROM sys.default_constraints AS dc
            JOIN sys.columns AS c ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
            WHERE dc.parent_object_id = OBJECT_ID(N'dbo.Users') AND c.name = N'SmsLoginExcluded'
        );
        EXEC(N'ALTER TABLE dbo.Users DROP CONSTRAINT ' + @constraint);
        ALTER TABLE dbo.Users DROP COLUMN SmsLoginExcluded;

        UPDATE dbo.Users SET Mobile = N'+۹۸ ۹۱۰-۰۰۰-۰۰۱۵' WHERE Mobile = N'09100000018';
        """);
    await fixture.Database.ExecuteSqlRawAsync("""
        CREATE TABLE dbo.__EFMigrationsHistory (
            MigrationId nvarchar(150) NOT NULL PRIMARY KEY,
            ProductVersion nvarchar(32) NOT NULL
        );
        EXEC(N'CREATE SCHEMA [fixture_deploy] AUTHORIZATION [dbo];');
        CREATE USER [fixture_deploy] WITHOUT LOGIN WITH DEFAULT_SCHEMA = [fixture_deploy];
        GRANT CREATE TABLE TO [fixture_deploy];
        GRANT ALTER ON SCHEMA::dbo TO [fixture_deploy];
        GRANT SELECT, INSERT, UPDATE ON SCHEMA::dbo TO [fixture_deploy];
        """);
    var script = fixture.GetService<IMigrator>().GenerateScript(
        "20240719102109_Add_ProductInventory_field",
        "20261107120000_AddSmsLogin",
        MigrationsSqlGenerationOptions.Idempotent);
    var batches = System.Text.RegularExpressions.Regex.Split(script, @"^GO\s*$",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    await fixture.Database.OpenConnectionAsync();
    try
    {
        await fixture.Database.ExecuteSqlRawAsync("""
            EXECUTE AS USER = N'fixture_deploy';
            IF SCHEMA_NAME() <> N'fixture_deploy' THROW 51000, 'Expected a non-dbo default schema.', 1;
            """);
        for (var run = 0; run < 2; run++)
        {
            foreach (var batch in batches.Where(b => !string.IsNullOrWhiteSpace(b)))
                await fixture.Database.ExecuteSqlRawAsync(batch);
        }
        await fixture.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID(N'dbo.SmsLoginChallenges',N'U') IS NULL
                THROW 51001, 'SMS challenge table must be created in dbo.', 1;
            REVERT;
            """);
    }
    finally
    {
        await fixture.Database.CloseConnectionAsync();
    }

    Check(MobileNumber.Normalize("+۹۸ (۹۱۰) ۰۰۰-۰۰۱۱") == adminPhone, "Normalize Persian international phone");
    Check(MobileNumber.Normalize("٠٩١٠٠٠٠٠٠١١") == adminPhone, "Normalize Arabic phone digits");
    Check(MobileNumber.Normalize("0910a000011") is null, "Reject invalid characters");

    await using (var duplicate = new WindowDbContext(options))
    {
        duplicate.Users.Add(CreateUser(adminPhone, legacyPassword, true));
        try
        {
            await duplicate.SaveChangesAsync();
            throw new InvalidOperationException("Expected unique normalized phone constraint.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
        }
    }

    Check(await fixture.Users.AsNoTracking().CountAsync(u =>
        EF.Property<string>(u, MobileLoginKey.Name) == disputedPhone &&
        EF.Property<bool>(u, MobileLoginKey.Excluded) && u.Password == legacyPassword) == 2,
        "Migration preserves and excludes both historical accounts sharing a mobile");
    Check(!((await Send(disputedPhone)).Sent) && sender.Count(disputedPhone) == 0,
        "Do not send a code or provision an account for a disputed mobile");
    await fixture.Users.Where(u => u.Mobile == disputedAlias)
        .ExecuteUpdateAsync(s => s.SetProperty(u => u.Mobile, "09100000017"));
    clock.Advance(TimeSpan.FromMinutes(2));
    Check(!((await Send(disputedPhone)).Sent) && sender.Count(disputedPhone) == 0,
        "A lone account flagged for resolution remains excluded");

    var oldChallenge = await Send(newlyDisputedPhone);
    Check(oldChallenge.Sent, "Start a challenge before a dispute");
    var incoming = CreateUser(newlyDisputedPhone, legacyPassword, true);
    fixture.Users.Add(incoming);
    fixture.Entry(incoming).Property(MobileLoginKey.Excluded).CurrentValue = true;
    await fixture.SaveChangesAsync();
    var rejectedVerification = await InContext(s => s.VerifyAsync(
        newlyDisputedPhone, oldChallenge.ChallengeId!.Value, sender.Code(newlyDisputedPhone), default));
    Check(rejectedVerification is { Account: null, RequiresPassword: true },
        "Recheck account eligibility when consuming a code");

    var adminChallenge = await Send(adminPhone);
    Check(adminChallenge.Sent && sender.Code(adminPhone).Length == 6, "Send six digits to normalized legacy account");
    var signedInAdmin = await Verify(adminPhone, adminChallenge, sender.Code(adminPhone));
    Check(signedInAdmin is { IsAdmin: true } && signedInAdmin.Id == admin.Id &&
        signedInAdmin.Password == legacyPassword, "Administrator can sign in and retains the existing password");
    Check(await Verify(adminPhone, adminChallenge, sender.Code(adminPhone)) is null, "Reject OTP replay");

    foreach (var ineligible in new[] { blockedPhone, deletedPhone })
    {
        var attempt = await Send(ineligible);
        Check(!attempt.Sent && sender.Count(ineligible) == 0, "Ineligible accounts must not receive a code");
    }

    var unverified = await Send(unverifiedPhone);
    var claimed = await Verify(unverifiedPhone, unverified, sender.Code(unverifiedPhone));
    Check(claimed is { IsMobileConfirm: true, Password: "!sms-only", ExpireMobileSMSDateTime: null } &&
        claimed.MobileActivationCode != "123456", "An unverified account loses its unproven credential");

    const string freshPhone = "09100000021";
    var sends = await Task.WhenAll(Send(freshPhone), Send(freshPhone));
    Check(sends.Count(s => s.Sent) == 1 && sender.Count(freshPhone) == 1, "Parallel requests send at most one code");
    var fresh = sends.Single(s => s.Sent);
    Check(!await fixture.Users.AsNoTracking().AnyAsync(u => u.Mobile == freshPhone), "Do not create account before proof");
    var freshCode = sender.Code(freshPhone);
    Check((await InContext(s => s.VerifyAsync(freshPhone, Guid.NewGuid(), freshCode, default))).Account is null, "Reject another browser challenge");
    var verifications = await Task.WhenAll(Verify(freshPhone, fresh, freshCode), Verify(freshPhone, fresh, freshCode));
    Check(verifications.Count(u => u is not null) == 1, "Consume a code once under parallel verification");
    Check(verifications.Single(u => u is not null) is { IsMobileConfirm: true, IsAdmin: false, Password: "!sms-only" } &&
        await fixture.Users.AsNoTracking().CountAsync(u => u.Mobile == freshPhone) == 1, "Create exactly one verified SMS-only account");

    const string retryPhone = "09100000022";
    var first = await Send(retryPhone);
    var originalCode = sender.Code(retryPhone);
    var wrong = DifferentFrom(originalCode);
    await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Verify(retryPhone, first, wrong)));
    Check(!((await Send(retryPhone, first.ChallengeId)).Sent), "Block early resend at the server");
    clock.Advance(TimeSpan.FromMinutes(2));
    Check(await Verify(retryPhone, first, sender.Code(retryPhone)) is null, "Reject expired codes");
    var second = await Send(retryPhone, first.ChallengeId);
    Check(second.Sent && second.ChallengeId != first.ChallengeId && sender.Count(retryPhone) == 2 &&
        sender.Code(retryPhone) != originalCode, "Resend creates a fresh challenge and code");
    await Verify(retryPhone, second, DifferentFrom(sender.Code(retryPhone)));
    Check(await Verify(retryPhone, second, sender.Code(retryPhone)) is null, "Resend preserves the five-guess limit");
    Check((await fixture.SmsLoginChallenges.AsNoTracking().SingleAsync(c => c.Mobile == retryPhone)).FailedAttempts == 5,
        "Parallel guesses are counted atomically");

    const string failedPhone = "09100000023";
    sender.RejectedMobile = failedPhone;
    var failure = await Send(failedPhone);
    Check(!failure.Sent && await Verify(failedPhone, failure, sender.Code(failedPhone)) is null &&
        !await fixture.Users.AsNoTracking().AnyAsync(u => u.Mobile == failedPhone), "Provider rejection must not authorize the code");
    sender.RejectedMobile = null;

    const string capPhone = "09100000024";
    var cap = await Send(capPhone);
    for (var i = 0; i < 2; i++)
    {
        clock.Advance(TimeSpan.FromMinutes(2));
        cap = await Send(capPhone, cap.ChallengeId);
        Check(cap.Sent, "Allow sends within the per-number budget");
    }
    clock.Advance(TimeSpan.FromMinutes(10));
    cap = await Send(capPhone, cap.ChallengeId);
    Check(cap.Sent, "Allow the fourth send in the rate window");
    clock.Advance(TimeSpan.FromMinutes(1));
    Check(!(await Send(capPhone, cap.ChallengeId)).Sent, "A window reset cannot shorten the current cooldown");
    clock.Advance(TimeSpan.FromMinutes(1));
    Check((await Send(capPhone, cap.ChallengeId)).Sent, "Allow resend once both limits expire");

    await using (var recoveryDb = new WindowDbContext(options))
    {
        var account = await recoveryDb.Users.SingleAsync(u => u.Mobile == freshPhone);
        account.MobileActivationCode = "543210";
        account.ExpireMobileSMSDateTime = DateTime.Now.AddMinutes(-3);
        await recoveryDb.SaveChangesAsync();

        var service = new UserService(new ConfigurationBuilder().Build(), new UserRepository(recoveryDb),
            null!, recoveryDb, null!, null!, sender, new Window.Application.Services.Services.MarketService(recoveryDb));
        var reset = new ResetPasswordViewModel
        {
            ActiveCode = "۵۴۳۲۱۰", Password = "new-fixture-password", ConfirmPassword = "new-fixture-password"
        };
        Check(await service.ResetUserPassword(reset, freshPhone) == ResetPasswordResult.WrongActiveCode, "Reject an expired recovery code");
        account.ExpireMobileSMSDateTime = DateTime.Now;
        await recoveryDb.SaveChangesAsync();
        Check(await service.ResetUserPassword(reset, freshPhone) == ResetPasswordResult.Success, "An SMS-only account can set a password");
        Check(await service.ResetUserPassword(reset, freshPhone) == ResetPasswordResult.WrongActiveCode, "Consume the recovery code once");
        Check(await recoveryDb.Users.AsNoTracking().AnyAsync(u => u.Mobile == freshPhone &&
            u.Password == PasswordHelper.EncodePasswordMd5(reset.Password)), "Store the existing password hash format");
    }

    await using (var adminDb = new WindowDbContext(options))
    {
        const string manualPhone = "09100000998";
        var pending = CreateUser(manualPhone, legacyPassword, confirmed: false);
        pending.ExpireMobileSMSDateTime = DateTime.Now.AddMinutes(2);
        adminDb.Users.Add(pending);
        await adminDb.SaveChangesAsync();

        var service = new UserService(new ConfigurationBuilder().Build(), new UserRepository(adminDb),
            null!, adminDb, null!, null!, sender, new Window.Application.Services.Services.MarketService(adminDb));
        Check(!await service.ConfirmMobileByAdmin(pending.Id, "09100000999", default), "Reject stale admin form");
        Check(!await service.ConfirmMobileByAdmin(blocked.Id, blockedPhone, default), "Do not activate a blocked account");
        Check(await service.ConfirmMobileByAdmin(pending.Id, manualPhone, default), "Confirm the stored eligible mobile");
        Check(!await service.ConfirmMobileByAdmin(pending.Id, manualPhone, default), "Repeat confirmation must not change the account");
        var saved = await adminDb.Users.AsNoTracking().SingleAsync(user => user.Id == pending.Id);
        Check(saved.IsMobileConfirm && saved.ExpireMobileSMSDateTime == null && saved.Password == legacyPassword,
            "Confirmation must invalidate the old code and preserve the password");
        Console.WriteLine("PASS: admin confirmation eligibility, stale form, replay and unchanged password.");
    }

    // Concurrent registration and store creation with independent contexts and connections.
    {
        try
        {
        const string concurrentPhone = "09100000081";
        await using var ctxA = new WindowDbContext(options);
        await using var ctxB = new WindowDbContext(options);
        var firstService = new UserService(new ConfigurationBuilder().Build(), new UserRepository(ctxA),
            null!, ctxA, null!, null!, sender, new Window.Application.Services.Services.MarketService(ctxA));
        var secondService = new UserService(new ConfigurationBuilder().Build(), new UserRepository(ctxB),
            null!, ctxB, null!, null!, sender, new Window.Application.Services.Services.MarketService(ctxB));
        var model = new RegisterUserViewModel
        {
            Mobile = concurrentPhone,
            Password = "concurrent-pass",
            RePassword = "concurrent-pass",
            AccountType = AccountType.Customer
        };

        var outcomes = await Task.WhenAll(firstService.RegisterUserAsync(model), secondService.RegisterUserAsync(model));
        Check(outcomes.Count(o => o == RegisterUserResponse.Success) == 1 &&
              outcomes.Count(o => o == RegisterUserResponse.MobileExist) == 1,
            "Concurrent registration yields one success and one controlled duplicate");
        Check(await ctxA.Users.AsNoTracking().CountAsync(u => u.Mobile == concurrentPhone) == 1,
            "Concurrent registration leaves exactly one account");

        Check(await secondService.CreatePendingSmsAccountAsync(concurrentPhone, true) is null,
            "Existing accounts cannot grant a new pre-verification store session");
        var owner = CreateUser("09100000082", legacyPassword, confirmed: true);
        ctxA.Users.Add(owner);
        await ctxA.SaveChangesAsync();

        var marketResults = await Task.WhenAll(
            new Window.Application.Services.Services.MarketService(ctxA).AddMarket(owner.Id, "فروشگاه رقابتی"),
            new Window.Application.Services.Services.MarketService(ctxB).AddMarket(owner.Id, "فروشگاه رقابتی"));
        Check(marketResults.Count(result => result) == 1 && marketResults.Any(result => !result),
            "Concurrent store creation yields one winner and no server error");
        Check(await ctxA.Market.AsNoTracking().CountAsync(m => m.UserId == owner.Id && !m.IsDelete) == 1,
            "Concurrent store creation leaves exactly one store");
        Console.WriteLine("PASS: concurrent account and store creation.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Concurrent registration/store creation failed.", ex);
        }
    }

    // SMS outbox: enqueue, rollback, dedupe, disabled rows, dispatch, retry and leases.
    {
        var disabledConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "false",
            ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = ""
        }).Build();
        var enabledConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "true",
            ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = "Register"
        }).Build();
        using var smsServices = new ServiceCollection()
            .AddDbContext<WindowDbContext>(builder => builder.UseSqlServer(connection))
            .BuildServiceProvider();
        var scopeFactory = smsServices.GetRequiredService<IServiceScopeFactory>();

        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, disabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:rollback", "09100000500", "123456")
                == SmsNotificationEnqueueResult.Disabled, "A disabled feature writes a final unsent row");
        }
        await using (var checkDb = new WindowDbContext(options))
            Check(!await checkDb.SmsNotificationOutbox.AnyAsync(), "An unsaved outbox row rolls back with the unit of work");

        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:1", "۰۹۱۰۰۰۰۰۵۰۱", "123456")
                == SmsNotificationEnqueueResult.Queued, "An enabled feature queues a row");
            Check(await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:1", "09100000501", "123456")
                == SmsNotificationEnqueueResult.Duplicate, "The normalized mobile deduplicates the event");
            await queueDb.SaveChangesAsync();
            Check(await queueDb.SmsNotificationOutbox.CountAsync(row => row.EventKey == "review:1") == 1,
                "Only one row exists per event and normalized mobile");
            Check(await queue.DispatchAsync("worker-a") == 1, "A ready row is delivered once");
        }
        Check(sender.Count("09100000501") == 1, "Exactly one provider call is made per row");
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-b") == 0, "An accepted row is not delivered again");
        }

        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, disabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:disabled", "09100000502", "123456");
            await queueDb.SaveChangesAsync();

            var enabledQueue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await enabledQueue.DispatchAsync("worker-c") == 0, "A disabled row is never sent after enabling the feature");
            Check(sender.Count("09100000502") == 0, "The disabled row produced no provider call");
        }

        const string retryMobile = "09100000503";
        sender.RejectedMobile = retryMobile;
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:retry", retryMobile, "123456");
            await queueDb.SaveChangesAsync();
            Check(await queue.DispatchAsync("worker-d") == 0, "A provider failure leaves the row pending");
            var row = await queueDb.SmsNotificationOutbox.AsNoTracking().SingleAsync(r => r.EventKey == "review:retry");
            Check(row.Status == SmsNotificationStatus.Pending && row.Attempts == 1, "The failure is recorded with retry state");
        }
        ((TestClock)clock).Advance(TimeSpan.FromMinutes(3));
        sender.RejectedMobile = null;
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-e") == 1, "The retry succeeds after the backoff window");
        }
        Check(sender.Count(retryMobile) == 2, "The retry produced the second provider call");

        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:lease", "09100000504", "123456");
            await queueDb.SaveChangesAsync();
            await queueDb.SmsNotificationOutbox.Where(r => r.EventKey == "review:lease")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.Status, SmsNotificationStatus.Sending)
                    .SetProperty(r => r.LeaseUntilUtc, clock.GetUtcNow().AddMinutes(-1)));
            Check(await queue.DispatchAsync("worker-f") == 1, "An expired lease is recovered");
        }
        Check(sender.Count("09100000504") == 1, "The recovered lease sends once");

        await using (var seedDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(seedDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:concurrent", "09100000505", "123456");
            await seedDb.SaveChangesAsync();
        }
        await using (var firstDb = new WindowDbContext(options))
        await using (var secondDb = new WindowDbContext(options))
        {
            var firstQueue = new SmsNotificationQueue(firstDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var secondQueue = new SmsNotificationQueue(secondDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var results = await Task.WhenAll(firstQueue.DispatchAsync("worker-concurrent-a"), secondQueue.DispatchAsync("worker-concurrent-b"));
            Check(results.Sum() == 1, "Only one concurrent worker delivers a row");
        }
        Check(sender.Count("09100000505") == 1, "The concurrent pair produces one provider call");

        const string exhaustedMobile = "09100000506";
        sender.RejectedMobile = exhaustedMobile;
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:exhausted", exhaustedMobile, "123456");
            await queueDb.SaveChangesAsync();
            await queueDb.SmsNotificationOutbox.Where(row => row.EventKey == "review:exhausted")
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Attempts, 4));
            Check(await queue.DispatchAsync("worker-g") == 0, "The final attempt is not reported as a success");
            var row = await queueDb.SmsNotificationOutbox.AsNoTracking().SingleAsync(r => r.EventKey == "review:exhausted");
            Check(row.Status == SmsNotificationStatus.Failed && row.Attempts == 5, "A row stops after the attempt limit");
        }
        sender.RejectedMobile = null;
        // Hook-driven races: caller unit of work, claim-time changes and late results.
        const string unsavedMobile = "09100000507";
        await using (var callerDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(callerDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, "review:unsaved", unsavedMobile, "123456");
            Check(await queue.DispatchAsync("worker-unsaved") == 0, "An unsaved caller row is invisible to the dispatcher");
            await callerDb.SaveChangesAsync();
        }
        await using (var checkDb = new WindowDbContext(options))
            Check(await checkDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == "review:unsaved"),
                "The caller's unsaved row survives dispatch and saves afterwards");
        await using (var cleanupDb = new WindowDbContext(options))
            await cleanupDb.SmsNotificationOutbox.Where(row => row.EventKey == "review:unsaved")
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, SmsNotificationStatus.Failed));

        async Task SeedAsync(string eventKey, string mobile)
        {
            await using var seedDb = new WindowDbContext(options);
            var queue = new SmsNotificationQueue(seedDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await queue.EnqueueAsync(SmsNotificationKind.SellerReviewRequestedAdmin, eventKey, mobile, "123456");
            await seedDb.SaveChangesAsync();
        }

        const string nextAttemptMobile = "09100000508";
        await SeedAsync("review:next-attempt", nextAttemptMobile);
        var nextAttemptHooks = new SmsDispatchHooks
        {
            BeforeClaim = async (id, ct) =>
            {
                await using var hookDb = new WindowDbContext(options);
                await hookDb.SmsNotificationOutbox.Where(row => row.Id == id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.NextAttemptAtUtc, clock.GetUtcNow().AddHours(1)), ct);
            }
        };
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-next", 1, nextAttemptHooks) == 0,
                "A row that becomes ineligible before claim is not claimed");
        }
        Check(sender.Count(nextAttemptMobile) == 0, "The claim-time change caused no send");

        const string deletedMobile = "09100000509";
        await SeedAsync("review:deleted", deletedMobile);
        var deleteHooks = new SmsDispatchHooks
        {
            BeforeClaim = async (id, ct) =>
            {
                await using var hookDb = new WindowDbContext(options);
                await hookDb.SmsNotificationOutbox.Where(row => row.Id == id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsDelete, true), ct);
            }
        };
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-deleted", 1, deleteHooks) == 0, "A deleted row is not claimed");
        }
        Check(sender.Count(deletedMobile) == 0, "The deleted row caused no send");

        const string leaseMobile = "09100000510";
        await SeedAsync("review:lease-lost", leaseMobile);
        var leaseHooks = new SmsDispatchHooks
        {
            AfterClaim = (_, _) => { ((TestClock)clock).Advance(TimeSpan.FromMinutes(5)); return Task.CompletedTask; }
        };
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-lease-lost", 1, leaseHooks) == 0, "A lease lost before send is not used");
        }
        Check(sender.Count(leaseMobile) == 0, "No send occurs after the lease is lost");
        await using (var cleanupDb = new WindowDbContext(options))
            await cleanupDb.SmsNotificationOutbox.Where(row => row.EventKey == "review:lease-lost")
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, SmsNotificationStatus.Failed));

        // The provider call stays in flight while another worker takes over the claim.
        const string lateMobile = "09100000511";
        await SeedAsync("review:late-result", lateMobile);
        var replacementClaim = Guid.NewGuid();
        var lateStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateHold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sender.Started = lateStarted;
        sender.Hold = lateHold;
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var dispatch = queue.DispatchAsync("worker-late", 1, new SmsDispatchHooks
            {
                BeforeSend = async (id, ct) =>
                {
                    await using var hookDb = new WindowDbContext(options);
                    var key = await hookDb.SmsNotificationOutbox.AsNoTracking()
                        .Where(row => row.Id == id).Select(row => row.EventKey).SingleAsync(ct);
                    Check(key == "review:late-result", "The late-result hook targets its own row");
                }
            });

            await lateStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await using (var takeover = new WindowDbContext(options))
            {
                await takeover.SmsNotificationOutbox.Where(row => row.EventKey == "review:late-result")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(row => row.ClaimToken, replacementClaim)
                        .SetProperty(row => row.LeaseUntilUtc, clock.GetUtcNow().AddMinutes(5))
                        .SetProperty(row => row.ProviderMessageId, "new-worker")
                        .SetProperty(row => row.NextAttemptAtUtc, clock.GetUtcNow().AddHours(1)));
            }

            lateHold.TrySetResult(true);
            Check(await dispatch == 0, "The late result is discarded after the claim changed");
            var lateRow = await queueDb.SmsNotificationOutbox.AsNoTracking()
                .SingleAsync(row => row.EventKey == "review:late-result");
            Check(lateRow.ClaimToken == replacementClaim
                && lateRow.Status == SmsNotificationStatus.Sending
                && lateRow.ProviderMessageId == "new-worker"
                && lateRow.NextAttemptAtUtc > clock.GetUtcNow(),
                "The old worker did not modify the new claim, state, result or retry time");
        }
        sender.Started = null;
        sender.Hold = null;

        // A long send keeps its live lease, so a second worker cannot send it concurrently.
        const string longMobile = "09100000512";
        await SeedAsync("review:long", longMobile);
        var longStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var longHold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sender.Started = longStarted;
        sender.Hold = longHold;
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var dispatch = queue.DispatchAsync("worker-long");

            await longStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await using (var secondDb = new WindowDbContext(options))
            {
                var secondWorker = new SmsNotificationQueue(secondDb, sender, enabledConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                Check(await secondWorker.DispatchAsync("worker-long-second") == 0,
                    "A live lease blocks a second worker during a long send");
            }

            longHold.TrySetResult(true);
            Check(await dispatch == 1, "The long send completes once");
        }
        Check(sender.Count(longMobile) == 1, "The long send produced one provider call");
        sender.Started = null;
        sender.Hold = null;

        // A claim changed by BeforeSend must block the provider call entirely.
        const string preSendMobile = "09100000513";
        await SeedAsync("review:pre-send-takeover", preSendMobile);
        var preSendClaim = Guid.NewGuid();
        var preSendHooks = new SmsDispatchHooks
        {
            BeforeSend = async (id, ct) =>
            {
                await using var hookDb = new WindowDbContext(options);
                var key = await hookDb.SmsNotificationOutbox.AsNoTracking()
                    .Where(row => row.Id == id).Select(row => row.EventKey).SingleAsync(ct);
                Check(key == "review:pre-send-takeover", "The pre-send hook targets its own row");
                await hookDb.SmsNotificationOutbox.Where(row => row.Id == id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(row => row.ClaimToken, preSendClaim)
                        .SetProperty(row => row.LeaseUntilUtc, clock.GetUtcNow().AddMinutes(5)), ct);
            }
        };
        await using (var queueDb = new WindowDbContext(options))
        {
            var queue = new SmsNotificationQueue(queueDb, sender, enabledConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await queue.DispatchAsync("worker-pre-send", 1, preSendHooks) == 0,
                "A claim lost immediately before send is not dispatched");
        }
        Check(sender.Count(preSendMobile) == 0, "No provider call happens after the pre-send ownership check fails");

        // Seller registration notification: both orderings, once per store, admin filtering.
        var registrationConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SmsNotifications:SellerRegisteredAdmin:Enabled"] = "true",
            ["SmsNotifications:SellerRegisteredAdmin:Template"] = OfflineSms.SellerRegistrationTemplate
        }).Build();
        await using (var db = new WindowDbContext(options))
        {
            var adminRole = await db.Roles.SingleAsync(role => role.RoleUniqueName == "Admin");
            var adminUser = CreateUser("09100000601", legacyPassword, confirmed: true);
            var multiRole = CreateUser("09100000602", legacyPassword, confirmed: true);
            var seller = CreateUser("09100000603", legacyPassword, confirmed: false);
            var normal = CreateUser("09100000604", legacyPassword, confirmed: true);
            db.Users.AddRange(adminUser, multiRole, seller, normal);
            await db.SaveChangesAsync();
            db.UserRoles.AddRange(
                new UserRole { UserId = adminUser.Id, RoleId = adminRole.Id },
                new UserRole { UserId = multiRole.Id, RoleId = adminRole.Id },
                new UserRole { UserId = multiRole.Id, RoleId = 4 });
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = seller.Id,
                MarketName = "فروشگاه اطلاع‌رسانی",
                CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            db.Market.Add(market);
            await db.SaveChangesAsync();

            var queue = new SmsNotificationQueue(db, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var eventKey = $"SellerRegistered:{market.Id}";

            Check(!await SellerRegistrationNotifier.TryEnqueueAsync(db, queue, market.Id),
                "An unconfirmed owner does not generate the registration event");
            await db.SaveChangesAsync();
            Check(!await db.SmsNotificationOutbox.AnyAsync(row => row.EventKey == eventKey),
                "No outbox row exists before the mobile is confirmed");

            seller.IsMobileConfirm = true;
            await db.SaveChangesAsync();
            Check(await SellerRegistrationNotifier.TryEnqueueAsync(db, queue, market.Id),
                "The confirmed owner generates the registration event once");
            await db.SaveChangesAsync();
            var rows = await db.SmsNotificationOutbox.Where(row => row.EventKey == eventKey).ToListAsync();
            Check(rows.Count == 3
                && rows.Any(row => row.RecipientMobile == "09100000011")
                && rows.Any(row => row.RecipientMobile == "09100000601")
                && rows.Any(row => row.RecipientMobile == "09100000602"),
                $"All eligible admins receive the event once (got {rows.Count}: {string.Join(",", rows.Select(row => row.RecipientMobile))})");
            Check(!await SellerRegistrationNotifier.TryEnqueueAsync(db, queue, market.Id),
                "A repeated call does not create the event again");

            adminUser.IsBan = true;
            await db.SaveChangesAsync();
            var adminMessagesBefore = sender.Count("09100000011");
            var dispatched = await queue.DispatchAsync("worker-registration");
            await using var freshDb = new WindowDbContext(options);
            var freshRows = await freshDb.SmsNotificationOutbox.Where(row => row.EventKey == eventKey).ToListAsync();
            var states = string.Join(" | ", freshRows.Select(row =>
                $"{row.RecipientMobile}:{row.Status}:attempts={row.Attempts}:next={row.NextAttemptAtUtc:O}:err={row.LastError}"));
            Check(dispatched == 2, $"Only the still-eligible admins are delivered (returned {dispatched}; {states})");
            Check(freshRows.Count(row => row.Status == SmsNotificationStatus.Sent) == 2
                && freshRows.Single(row => row.RecipientMobile == "09100000601").Status == SmsNotificationStatus.Skipped,
                $"Final states show two sends and one skipped recipient ({states})");
            Check(sender.Count("09100000601") == 0
                && sender.Count("09100000011") == adminMessagesBefore + 1
                && sender.Count("09100000602") == 1,
                $"The banned recipient is skipped and the eligible recipients receive one message each (011={sender.Count("09100000011")}/{adminMessagesBefore}, 601={sender.Count("09100000601")}, 602={sender.Count("09100000602")})");
        }
        Console.WriteLine("PASS: SMS outbox enqueue, rollback, dedupe, disabled, retry, lease and concurrency checks.");
    }

    // Seller registration event: baseline, concurrency, no-admin and rollback.
    {
        var registrationConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SmsNotifications:SellerRegisteredAdmin:Enabled"] = "true",
            ["SmsNotifications:SellerRegisteredAdmin:Template"] = OfflineSms.SellerRegistrationTemplate
        }).Build();
        using var smsServices = new ServiceCollection()
            .AddDbContext<WindowDbContext>(builder => builder.UseSqlServer(connection))
            .BuildServiceProvider();
        var scopeFactory = smsServices.GetRequiredService<IServiceScopeFactory>();

        await using (var baselineDb = new WindowDbContext(options))
        {
            var owner = CreateUser("09100000701", legacyPassword, confirmed: true);
            baselineDb.Users.Add(owner);
            await baselineDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id,
                MarketName = "فروشگاه تاریخی",
                CreateDate = DateTime.Now.AddYears(-1),
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                SellerRegistrationNotifiedAtUtc = DateTime.UtcNow.AddYears(-1)
            };
            baselineDb.Market.Add(market);
            await baselineDb.SaveChangesAsync();
            var queue = new SmsNotificationQueue(baselineDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(!await SellerRegistrationNotifier.TryEnqueueAsync(baselineDb, queue, market.Id),
                "A baseline historical store generates no registration event");
            await baselineDb.SaveChangesAsync();
            Check(!await baselineDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == $"SellerRegistered:{market.Id}"),
                "The baseline store produces no outbox rows");
        }

        await using (var concurrentDb = new WindowDbContext(options))
        {
            var owner = CreateUser("09100000702", legacyPassword, confirmed: true);
            concurrentDb.Users.Add(owner);
            await concurrentDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه رقابتی ثبت‌نام", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            concurrentDb.Market.Add(market);
            await concurrentDb.SaveChangesAsync();
            var marketId = market.Id;

            await using var firstDb = new WindowDbContext(options);
            await using var secondDb = new WindowDbContext(options);
            var firstQueue = new SmsNotificationQueue(firstDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var secondQueue = new SmsNotificationQueue(secondDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);

            async Task<bool> Run(WindowDbContext db, SmsNotificationQueue queue)
            {
                var result = await SellerRegistrationNotifier.TryEnqueueAsync(db, queue, marketId);
                await db.SaveChangesAsync();
                return result;
            }

            var results = await Task.WhenAll(Run(firstDb, firstQueue), Run(secondDb, secondQueue));
            Check(results.Count(result => result) == 1, "Exactly one concurrent writer claims the registration event");
            await using var checkDb = new WindowDbContext(options);
            var eventRows = await checkDb.SmsNotificationOutbox.Where(row => row.EventKey == $"SellerRegistered:{marketId}").ToListAsync();
            Check(eventRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                "Concurrent notification creates one row per normalized mobile");
        }

        await using (var noAdminDb = new WindowDbContext(options))
        {
            var previouslyActiveIds = await noAdminDb.Users.AsNoTracking()
                .Where(user => !user.IsDelete && !user.IsBan).Select(user => user.Id).ToListAsync();
            await noAdminDb.Users.Where(user => previouslyActiveIds.Contains(user.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsBan, true));
            var owner = CreateUser("09100000703", legacyPassword, confirmed: true);
            noAdminDb.Users.Add(owner);
            await noAdminDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه بدون ادمین", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            noAdminDb.Market.Add(market);
            await noAdminDb.SaveChangesAsync();

            var queue = new SmsNotificationQueue(noAdminDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await SellerRegistrationNotifier.TryEnqueueAsync(noAdminDb, queue, market.Id),
                "A store with no eligible admin still records the one-time event");
            await noAdminDb.SaveChangesAsync();
            Check(!await noAdminDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == $"SellerRegistered:{market.Id}"),
                "No outbox rows exist without an eligible admin");
            Check(!await SellerRegistrationNotifier.TryEnqueueAsync(noAdminDb, queue, market.Id),
                "A later call does not regenerate the event without an admin");
            await noAdminDb.Users.Where(user => previouslyActiveIds.Contains(user.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsBan, false));
        }

        string rollbackEventKey;
        await using (var rollbackDb = new WindowDbContext(options))
        {
            var owner = CreateUser("09100000704", legacyPassword, confirmed: false);
            rollbackDb.Users.Add(owner);
            await rollbackDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه rollback", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            rollbackDb.Market.Add(market);
            await rollbackDb.SaveChangesAsync();
            rollbackEventKey = $"SellerRegistered:{market.Id}";

            var queue = new SmsNotificationQueue(rollbackDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            await using var transaction = await rollbackDb.Database.BeginTransactionAsync();
            owner.IsMobileConfirm = true;
            await rollbackDb.SaveChangesAsync();
            await SellerRegistrationNotifier.TryEnqueueAsync(rollbackDb, queue, market.Id);
            await rollbackDb.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        await using (var verifyRollbackDb = new WindowDbContext(options))
        {
            var owner = await verifyRollbackDb.Users.AsNoTracking().SingleAsync(user => user.Mobile == "09100000704");
            Check(!owner.IsMobileConfirm, "The mobile confirmation rolls back with the outbox write");
            Check(!await verifyRollbackDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == rollbackEventKey),
                "No registration row survives the rollback");
        }
        // Real ActiveUserMobile transaction with an injected outbox-save failure.
        var interceptor = new FailOutboxSaveInterceptor();
        var failingOptions = new DbContextOptionsBuilder<WindowDbContext>()
            .UseSqlServer(connection)
            .AddInterceptors(interceptor)
            .Options;

        await using (var setupDb = new WindowDbContext(options))
        {
            var owner = CreateUser("09100000705", legacyPassword, confirmed: false);
            owner.MobileActivationCode = "123456";
            setupDb.Users.Add(owner);
            await setupDb.SaveChangesAsync();
            setupDb.Market.Add(new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه rollback واقعی", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            });
            await setupDb.SaveChangesAsync();
        }

        await using (var failingDb = new WindowDbContext(failingOptions))
        {
            var queue = new SmsNotificationQueue(failingDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var service = new UserService(new ConfigurationBuilder().Build(), new UserRepository(failingDb),
                null!, failingDb, null!, null!, sender, new Window.Application.Services.Services.MarketService(failingDb), queue);
            var activation = new Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeViewModel
            {
                Mobile = "09100000705",
                MobileActiveCode = "123456"
            };
            try
            {
                await service.ActiveUserMobile(activation);
                Check(false, "The injected outbox failure must be surfaced");
            }
            catch (InvalidOperationException ex) when (ex.Message == "injected outbox failure")
            {
            }
        }

        ulong rollbackRealMarketId;
        await using (var verifyDb = new WindowDbContext(options))
        {
            var user = await verifyDb.Users.AsNoTracking().SingleAsync(item => item.Mobile == "09100000705");
            var market = await verifyDb.Market.AsNoTracking().SingleAsync(item => item.UserId == user.Id);
            rollbackRealMarketId = market.Id;
            Check(!user.IsMobileConfirm, "ActiveUserMobile failure leaves the mobile unconfirmed");
            Check(market.SellerRegistrationNotifiedAtUtc is null, "The one-time marker rolls back with the outbox failure");
            Check(!await verifyDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == $"SellerRegistered:{market.Id}"),
                "No outbox row survives the injected failure");
        }

        interceptor.Fail = false;
        await using (var retryDb = new WindowDbContext(failingOptions))
        {
            var queue = new SmsNotificationQueue(retryDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var service = new UserService(new ConfigurationBuilder().Build(), new UserRepository(retryDb),
                null!, retryDb, null!, null!, sender, new Window.Application.Services.Services.MarketService(retryDb), queue);
            var activation = new Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeViewModel
            {
                Mobile = "09100000705",
                MobileActiveCode = "123456"
            };
            Check(await service.ActiveUserMobile(activation) == Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeResult.Success,
                "Retry succeeds after the injected failure is removed");
        }
        await using (var verifyRetryDb = new WindowDbContext(options))
        {
            var user = await verifyRetryDb.Users.AsNoTracking().SingleAsync(item => item.Mobile == "09100000705");
            var market = await verifyRetryDb.Market.AsNoTracking().SingleAsync(item => item.Id == rollbackRealMarketId);
            Check(user.IsMobileConfirm && market.SellerRegistrationNotifiedAtUtc is not null,
                "The retry confirms the mobile and records the event");
            var rows = await verifyRetryDb.SmsNotificationOutbox
                .Where(row => row.EventKey == $"SellerRegistered:{market.Id}").ToListAsync();
            Check(rows.Count >= 1 && rows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                "The retry creates one row per recipient without duplicates");
        }

        // Deleted Admin assignments and deleted Admin roles grant no recipient eligibility.
        await using (var roleDb = new WindowDbContext(options))
        {
            var deletedRole = new Role
            {
                Title = "Deleted Admin", RoleUniqueName = "Admin", IsDelete = true, CreateDate = DateTime.Now
            };
            var deletedRoleUser = CreateUser("09100000706", legacyPassword, confirmed: true);
            var deletedAssignmentUser = CreateUser("09100000707", legacyPassword, confirmed: true);
            roleDb.Roles.Add(deletedRole);
            roleDb.Users.AddRange(deletedRoleUser, deletedAssignmentUser);
            await roleDb.SaveChangesAsync();

            var activeAdminRole = await roleDb.Roles.SingleAsync(role => role.RoleUniqueName == "Admin" && !role.IsDelete);
            roleDb.UserRoles.AddRange(
                new UserRole { UserId = deletedRoleUser.Id, RoleId = deletedRole.Id },
                new UserRole { UserId = deletedAssignmentUser.Id, RoleId = activeAdminRole.Id, IsDelete = true });
            await roleDb.SaveChangesAsync();

            var owner = CreateUser("09100000708", legacyPassword, confirmed: true);
            roleDb.Users.Add(owner);
            await roleDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه نقش حذف‌شده", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            roleDb.Market.Add(market);
            await roleDb.SaveChangesAsync();

            var queue = new SmsNotificationQueue(roleDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await SellerRegistrationNotifier.TryEnqueueAsync(roleDb, queue, market.Id),
                "The event is recorded when only ineligible admin shapes exist");
            await roleDb.SaveChangesAsync();
            var rows = await roleDb.SmsNotificationOutbox
                .Where(row => row.EventKey == $"SellerRegistered:{market.Id}").ToListAsync();
            Check(rows.All(row => row.RecipientMobile != "09100000706" && row.RecipientMobile != "09100000707"),
                "A deleted Admin role and a deleted Admin assignment are not recipients");
        }

        // A role removed before dispatch skips the row; IsAdmin stays eligible independently.
        await using (var roleChangeDb = new WindowDbContext(options))
        {
            var adminRole = await roleChangeDb.Roles.SingleAsync(role => role.RoleUniqueName == "Admin" && !role.IsDelete);
            var roleOnly = CreateUser("09100000801", legacyPassword, confirmed: true);
            var isAdminUser = CreateUser("09100000802", legacyPassword, confirmed: true);
            isAdminUser.IsAdmin = true;
            var owner = CreateUser("09100000803", legacyPassword, confirmed: true);
            roleChangeDb.Users.AddRange(roleOnly, isAdminUser, owner);
            await roleChangeDb.SaveChangesAsync();
            roleChangeDb.UserRoles.AddRange(
                new UserRole { UserId = roleOnly.Id, RoleId = adminRole.Id },
                new UserRole { UserId = isAdminUser.Id, RoleId = adminRole.Id, IsDelete = true });
            await roleChangeDb.SaveChangesAsync();

            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه حذف نقش", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            roleChangeDb.Market.Add(market);
            await roleChangeDb.SaveChangesAsync();

            var queue = new SmsNotificationQueue(roleChangeDb, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            Check(await SellerRegistrationNotifier.TryEnqueueAsync(roleChangeDb, queue, market.Id),
                "The event is queued before the role is removed");
            await roleChangeDb.SaveChangesAsync();

            await roleChangeDb.UserRoles.Where(assignment => assignment.UserId == roleOnly.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(assignment => assignment.IsDelete, true));

            await queue.DispatchAsync("worker-role-removed");
            await using var freshRoleDb = new WindowDbContext(options);
            var roleRows = await freshRoleDb.SmsNotificationOutbox
                .Where(row => row.EventKey == $"SellerRegistered:{market.Id}").ToListAsync();
            Check(roleRows.Single(row => row.RecipientMobile == "09100000801").Status == SmsNotificationStatus.Skipped,
                "Removing the Admin assignment before dispatch skips the recipient");
            Check(sender.Count("09100000801") == 0, "The skipped recipient receives no SMS");
            Check(roleRows.Single(row => row.RecipientMobile == "09100000802").Status == SmsNotificationStatus.Sent,
                "IsAdmin remains eligible even with a deleted Admin role");
            Check(sender.Count("09100000802") == 1, "The IsAdmin recipient receives one SMS");
        }

        // Review-cycle event: one set per cycle, no duplicate in the same cycle, new set for a new cycle.
        await using (var reviewDb = new WindowDbContext(options))
        {
            var reviewConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "true",
                ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = OfflineSms.SellerRegistrationTemplate
            }).Build();

            var owner = CreateUser("09100000901", legacyPassword, confirmed: true);
            reviewDb.Users.Add(owner);
            await reviewDb.SaveChangesAsync();
            var market = new Window.Domain.Entities.Market.Market
            {
                UserId = owner.Id, MarketName = "فروشگاه بررسی", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
            };
            reviewDb.Market.Add(market);
            await reviewDb.SaveChangesAsync();

            var queue = new SmsNotificationQueue(reviewDb, sender, reviewConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var cycleOne = Guid.NewGuid();
            Check(await SellerReviewNotifier.TryEnqueueAsync(reviewDb, queue, market.Id, cycleOne, market.MarketName) >= 1,
                "The first review cycle creates one row per eligible admin");
            await reviewDb.SaveChangesAsync();
            var firstRows = await reviewDb.SmsNotificationOutbox
                .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{market.Id}:")).ToListAsync();
            Check(firstRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                "The review cycle has one row per normalized mobile");

            await SellerReviewNotifier.TryEnqueueAsync(reviewDb, queue, market.Id, cycleOne, market.MarketName);
            await reviewDb.SaveChangesAsync();
            var sameCycleRows = await reviewDb.SmsNotificationOutbox
                .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{market.Id}:")).ToListAsync();
            Check(sameCycleRows.Count == firstRows.Count, "A repeated call in the same cycle creates no duplicate");

            var cycleTwo = Guid.NewGuid();
            await SellerReviewNotifier.TryEnqueueAsync(reviewDb, queue, market.Id, cycleTwo, market.MarketName);
            await reviewDb.SaveChangesAsync();
            var newCycleRows = await reviewDb.SmsNotificationOutbox
                .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{market.Id}:")).ToListAsync();
            Check(newCycleRows.Count > firstRows.Count, "A new review cycle creates a new set of rows");

            // Real service path: first edit starts a cycle, second edit reuses it.
            var pathOwner = CreateUser("09100001001", legacyPassword, confirmed: true);
            reviewDb.Users.Add(pathOwner);
            await reviewDb.SaveChangesAsync();

            var countryRow = new Window.Domain.Entities.Location.State { Title = "Fixture Country", UniqueName = "fixture-country" };
            var stateRow = new Window.Domain.Entities.Location.State { Title = "Fixture State", UniqueName = "fixture-state", Parent = countryRow };
            var cityRow = new Window.Domain.Entities.Location.State { Title = "Fixture City", UniqueName = "fixture-city", Parent = stateRow };
            reviewDb.States.AddRange(countryRow, stateRow, cityRow);
            await reviewDb.SaveChangesAsync();
            var countryId = countryRow.Id;
            var stateId = stateRow.Id;
            var cityId = cityRow.Id;
            var pathMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = pathOwner.Id, MarketName = "فروشگاه مسیر واقعی", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(pathMarket);
            await reviewDb.SaveChangesAsync();
            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = pathOwner.Id, MarketId = pathMarket.Id, NationalCode = "1111111111",
                CompanyName = "شرکت اول", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                PhotoOfBusinessLicense = "", PhotoOfNationalCode = "", CompanyLogo = ""
            });
            await reviewDb.SaveChangesAsync();

            var pathQueue = new SmsNotificationQueue(reviewDb, sender, reviewConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var sellerService = new SellerService(reviewDb, null!, null!, sender, pathQueue);
            var adminMessagesBefore = sender.Count("09100000011");
            var firstEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1111111112", CompanyName = "شرکت اول", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = 1, StateId = 2, CityId = 3,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };
            Check(await sellerService.UpdateSellerPersonalInfoFromSellerPanel(firstEdit, pathOwner.Id)
                == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success, "The first real edit succeeds");

            Guid? firstCycle;
            int firstPathRows;
            await using (var pathCheckDb = new WindowDbContext(options))
            {
                var savedInfo = await pathCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == pathOwner.Id);
                var savedMarket = await pathCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == pathMarket.Id);
                var pathRows = await pathCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{pathMarket.Id}:")).ToListAsync();
                firstCycle = savedMarket.ReviewCycleId;
                firstPathRows = pathRows.Count;
                Check(savedInfo.NationalCode == "1111111112", "The real edit persists the profile field");
                Check(savedInfo.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && savedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The real edit moves both states to review");
                Check(firstCycle is not null, "The real edit creates a review cycle");
                Check(savedMarket.ReviewSubmittedAtUtc is null,
                    "An automatic edit cycle does not store an explicit submission time");
                Check(firstPathRows >= 1 && pathRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "The real edit creates one outbox row per eligible admin");
            }
            Check(sender.Count("09100000011") == adminMessagesBefore, "No SMS is sent inside the update request");

            await using (var secondDb = new WindowDbContext(options))
            {
                var secondQueue = new SmsNotificationQueue(secondDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var secondService = new SellerService(secondDb, null!, null!, sender, secondQueue);
                var secondEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1111111112", CompanyName = "شرکت دوم", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await secondService.UpdateSellerPersonalInfoFromSellerPanel(secondEdit, pathOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success, "The second edit in the same cycle succeeds");
            }
            await using (var secondCheckDb = new WindowDbContext(options))
            {
                var savedInfo = await secondCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == pathOwner.Id);
                var savedMarket = await secondCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == pathMarket.Id);
                var pathRows = await secondCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{pathMarket.Id}:")).ToListAsync();
                Check(savedInfo.CompanyName == "شرکت دوم", "The second edit persists the new field");
                Check(savedMarket.ReviewCycleId == firstCycle, "The second edit reuses the open cycle");
                Check(pathRows.Count == firstPathRows, "The second edit creates no new outbox rows");
            }

            // Scenario 1: no-change submission from the real service path.
            var noChangeModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1111111112", CompanyName = "شرکت دوم", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };
            await using (var noChangeDb = new WindowDbContext(options))
            {
                var noChangeQueue = new SmsNotificationQueue(noChangeDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var noChangeService = new SellerService(noChangeDb, null!, null!, sender, noChangeQueue);
                Check(await noChangeService.UpdateSellerPersonalInfoFromSellerPanel(noChangeModel, pathOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "An unchanged profile submission succeeds");
            }
            await using (var noChangeCheckDb = new WindowDbContext(options))
            {
                var noChangeInfo = await noChangeCheckDb.MarketPersonalInfo.AsNoTracking()
                    .SingleAsync(item => item.UserId == pathOwner.Id);
                var noChangeMarket = await noChangeCheckDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == pathMarket.Id);
                var noChangeRows = await noChangeCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{pathMarket.Id}:")).ToListAsync();
                Check(noChangeInfo.NationalCode == "1111111112" && noChangeInfo.CompanyName == "شرکت دوم",
                    "The unchanged submission keeps the saved profile values");
                Check(noChangeInfo.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && noChangeMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The unchanged submission keeps both review states");
                Check(noChangeMarket.ReviewCycleId == firstCycle, "The unchanged submission keeps the review cycle");
                Check(noChangeRows.Count == firstPathRows, "The unchanged submission creates no outbox rows");
            }

            // Scenario 2: an injected outbox failure rolls back the real edit; the retry succeeds once.
            var reviewFailureOwner = CreateUser("09100001003", legacyPassword, confirmed: true);
            reviewDb.Users.Add(reviewFailureOwner);
            await reviewDb.SaveChangesAsync();
            var reviewFailureMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = reviewFailureOwner.Id, MarketName = "فروشگاه خطای outbox", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(reviewFailureMarket);
            await reviewDb.SaveChangesAsync();
            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = reviewFailureOwner.Id, MarketId = reviewFailureMarket.Id, NationalCode = "1333333333",
                CompanyName = "شرکت خطا", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                PhotoOfBusinessLicense = "", PhotoOfNationalCode = "", CompanyLogo = ""
            });
            await reviewDb.SaveChangesAsync();

            var reviewFailureInterceptor = new FailOutboxSaveInterceptor();
            var reviewFailureOptions = new DbContextOptionsBuilder<WindowDbContext>()
                .UseSqlServer(connection)
                .AddInterceptors(reviewFailureInterceptor)
                .Options;
            var reviewFailureModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1333333334", CompanyName = "شرکت خطا", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };

            await using (var reviewFailingDb = new WindowDbContext(reviewFailureOptions))
            {
                var reviewFailingQueue = new SmsNotificationQueue(reviewFailingDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var reviewFailingService = new SellerService(reviewFailingDb, null!, null!, sender, reviewFailingQueue);
                try
                {
                    await reviewFailingService.UpdateSellerPersonalInfoFromSellerPanel(reviewFailureModel, reviewFailureOwner.Id);
                    Check(false, "The injected outbox failure must be surfaced");
                }
                catch (InvalidOperationException ex) when (ex.Message == "injected outbox failure")
                {
                }
            }
            await using (var reviewFailureCheckDb = new WindowDbContext(options))
            {
                var failedInfo = await reviewFailureCheckDb.MarketPersonalInfo.AsNoTracking()
                    .SingleAsync(item => item.UserId == reviewFailureOwner.Id);
                var failedMarket = await reviewFailureCheckDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == reviewFailureMarket.Id);
                var failedRows = await reviewFailureCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{reviewFailureMarket.Id}:")).ToListAsync();
                Check(failedInfo.NationalCode == "1333333333", "The profile change rolls back after the outbox failure");
                Check(failedInfo.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
                    && failedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                    "Both review states roll back after the outbox failure");
                Check(failedMarket.ReviewCycleId is null, "No new review cycle remains after the failure");
                Check(failedRows.Count == 0, "No review outbox row remains after the failure");
            }

            reviewFailureInterceptor.Fail = false;
            await using (var reviewRetryDb = new WindowDbContext(reviewFailureOptions))
            {
                var reviewRetryQueue = new SmsNotificationQueue(reviewRetryDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var reviewRetryService = new SellerService(reviewRetryDb, null!, null!, sender, reviewRetryQueue);
                Check(await reviewRetryService.UpdateSellerPersonalInfoFromSellerPanel(reviewFailureModel, reviewFailureOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "The retry succeeds after the injected failure is removed");
            }
            await using (var reviewRetryCheckDb = new WindowDbContext(options))
            {
                var retriedMarket = await reviewRetryCheckDb.Market.AsNoTracking()
                    .SingleAsync(item => item.Id == reviewFailureMarket.Id);
                var retriedRows = await reviewRetryCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{reviewFailureMarket.Id}:")).ToListAsync();
                Check(retriedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && retriedMarket.ReviewCycleId is not null,
                    "The retry stores the review state and cycle");
                Check(retriedRows.Count >= 1 && retriedRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "The retry creates one review row per recipient without duplicates");
            }

            // Scenario: admin decision (accept and reject) then a new seller cycle.
            await using (var decisionDb = new WindowDbContext(options))
            {
                var decisionService = new SellerService(decisionDb, null!, null!, sender, null);
                var accept = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                    ActivationTariff = 0
                };
                Check(await decisionService.ChangeMarketStateFromAdminPanel(accept, pathMarket.Id),
                    "The admin accepts the store out of review");
            }
            await using (var postAcceptDb = new WindowDbContext(options))
            {
                var postAcceptQueue = new SmsNotificationQueue(postAcceptDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var postAcceptService = new SellerService(postAcceptDb, null!, null!, sender, postAcceptQueue);
                var edit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1111111113", CompanyName = "شرکت دوم", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                    CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await postAcceptService.UpdateSellerPersonalInfoFromSellerPanel(edit, pathOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "The seller edit after approval succeeds");
            }
            Guid? secondCycle;
            await using (var postAcceptCheckDb = new WindowDbContext(options))
            {
                var info = await postAcceptCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == pathOwner.Id);
                var postAcceptMarket = await postAcceptCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == pathMarket.Id);
                var oldRows = await postAcceptCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey == $"SellerReviewRequested:{pathMarket.Id}:{firstCycle:N}").ToListAsync();
                var allRows = await postAcceptCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{pathMarket.Id}:")).ToListAsync();
                secondCycle = postAcceptMarket.ReviewCycleId;
                var newRows = allRows.Where(row => row.EventKey != $"SellerReviewRequested:{pathMarket.Id}:{firstCycle:N}").ToList();
                Check(info.NationalCode == "1111111113" && info.MarketPersonalsInfoState
                        == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && postAcceptMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The post-approval edit is stored back in review");
                Check(secondCycle is not null && secondCycle != firstCycle, "The post-approval edit creates a new cycle");
                Check(oldRows.Count == firstPathRows, "The previous cycle's outbox rows are preserved");
                Check(newRows.Count >= 1 && newRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "The new cycle creates one row per eligible recipient");
            }

            await using (var rejectDb = new WindowDbContext(options))
            {
                var rejectService = new SellerService(rejectDb, null!, null!, sender, null);
                var reject = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected,
                    RejectedNote = "اصلاح کنید", ActivationTariff = 0
                };
                Check(await rejectService.ChangeMarketStateFromAdminPanel(reject, pathMarket.Id),
                    "The admin rejects the store out of review");
            }
            await using (var postRejectDb = new WindowDbContext(options))
            {
                var postRejectQueue = new SmsNotificationQueue(postRejectDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var postRejectService = new SellerService(postRejectDb, null!, null!, sender, postRejectQueue);
                var edit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1111111114", CompanyName = "شرکت دوم", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                    CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await postRejectService.UpdateSellerPersonalInfoFromSellerPanel(edit, pathOwner.Id, submitForReview: true)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "The seller resubmission after rejection succeeds");
            }
            await using (var postRejectCheckDb = new WindowDbContext(options))
            {
                var postRejectMarket = await postRejectCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == pathMarket.Id);
                Check(postRejectMarket.ReviewCycleId is not null && postRejectMarket.ReviewCycleId != secondCycle,
                    "The post-rejection edit creates another new cycle");
                Check(postRejectMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The post-rejection edit returns to review");
            }

            // Explicit submission from a new WaitingForCompleteInfoFromSeller profile:
            // concurrent requests in one cycle must create one cycle and one notification set.
            var submitOwner = CreateUser("09100001902", legacyPassword, confirmed: true);
            reviewDb.Users.Add(submitOwner);
            await reviewDb.SaveChangesAsync();
            var submitMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = submitOwner.Id, MarketName = "فروشگاه ارسال صریح", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            reviewDb.Market.Add(submitMarket);
            await reviewDb.SaveChangesAsync();
            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = submitOwner.Id, MarketId = submitMarket.Id, NationalCode = "1555555555",
                CompanyName = "شرکت ارسال صریح", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                PhotoOfBusinessLicense = "license.jpg", PhotoOfNationalCode = "national.jpg", CompanyLogo = "logo.jpg"
            });
            await reviewDb.SaveChangesAsync();

            var submitModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1555555555", CompanyName = "شرکت ارسال صریح", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };
            async Task<Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul> SubmitConcurrentAsync()
            {
                await using var submitDb = new WindowDbContext(options);
                var submitQueue = new SmsNotificationQueue(submitDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var submitService = new SellerService(submitDb, null!, null!, sender, submitQueue);
                return await submitService.UpdateSellerPersonalInfoFromSellerPanel(submitModel, submitOwner.Id, submitForReview: true);
            }
            var concurrentResults = await Task.WhenAll(SubmitConcurrentAsync(), SubmitConcurrentAsync());
            Check(concurrentResults.All(result => result == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success),
                "Both concurrent explicit submissions return success");
            await using (var submitCheckDb = new WindowDbContext(options))
            {
                var submittedMarket = await submitCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == submitMarket.Id);
                var submittedProfile = await submitCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == submitOwner.Id);
                var reviewRows = await submitCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{submitMarket.Id}:"))
                    .ToListAsync();
                Check(submittedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && submittedProfile.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "Concurrent explicit submission moves both states to review");
                Check(submittedMarket.ReviewCycleId is not null && submittedMarket.ReviewSubmittedAtUtc is not null,
                    "Concurrent explicit submission stores one cycle and one submission time");
                Check(reviewRows.Count >= 1
                    && reviewRows.Select(row => row.EventKey).Distinct().Count() == 1
                    && reviewRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "Concurrent explicit submission creates one notification set without duplicate recipients");
            }

            Console.WriteLine("PASS: concurrent explicit submission creates one cycle and one notification set.");

            // Disabled review template through the real edit, then a new cycle after enabling.
            var drOwner = CreateUser("09100001201", legacyPassword, confirmed: true);
            reviewDb.Users.Add(drOwner);
            await reviewDb.SaveChangesAsync();
            var drMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = drOwner.Id, MarketName = "فروشگاه قالب غیرفعال بررسی", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(drMarket);
            await reviewDb.SaveChangesAsync();
            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = drOwner.Id, MarketId = drMarket.Id, NationalCode = "1444444444",
                CompanyName = "شرکت قالب غیرفعال", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                PhotoOfBusinessLicense = "", PhotoOfNationalCode = "", CompanyLogo = ""
            });
            await reviewDb.SaveChangesAsync();

            var drDisabledConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "false",
                ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = OfflineSms.SellerReviewRequestedTemplate
            }).Build();
            var drBaselineMessages = sender.Count("09100000011");
            await using (var drDb = new WindowDbContext(options))
            {
                var drQueue = new SmsNotificationQueue(drDb, sender, drDisabledConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var drService = new SellerService(drDb, null!, null!, sender, drQueue);
                var drEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1444444445", CompanyName = "شرکت قالب غیرفعال", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await drService.UpdateSellerPersonalInfoFromSellerPanel(drEdit, drOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A real edit saves while the review template is disabled");
            }
            Guid? drCycle;
            int drRowCount;
            await using (var drCheckDb = new WindowDbContext(options))
            {
                var drInfo = await drCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == drOwner.Id);
                var drMarketRow = await drCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == drMarket.Id);
                var drRows = await drCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{drMarket.Id}:")).ToListAsync();
                drCycle = drMarketRow.ReviewCycleId;
                drRowCount = drRows.Count;
                Check(drInfo.NationalCode == "1444444445"
                    && drInfo.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && drMarketRow.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The disabled-template edit saves the profile and both review states");
                Check(drCycle is not null && drRows.Count >= 1 && drRows.All(row => row.Status == SmsNotificationStatus.Disabled),
                    "The disabled-template cycle rows are final and unsent");
            }
            Check(sender.Count("09100000011") == drBaselineMessages, "No SMS is sent during the disabled-template save");
            await using (var drDispatchDb = new WindowDbContext(options))
            {
                var drEnabledQueue = new SmsNotificationQueue(drDispatchDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                await drEnabledQueue.DispatchAsync("worker-dr-disabled");
                var drStillDisabled = await drDispatchDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{drMarket.Id}:")).ToListAsync();
                Check(drStillDisabled.All(row => row.Status == SmsNotificationStatus.Disabled),
                    "Enabling the template does not send the old disabled review rows");
            }

            await using (var drAcceptDb = new WindowDbContext(options))
            {
                var drAcceptService = new SellerService(drAcceptDb, null!, null!, sender, null);
                var drAccept = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                    ActivationTariff = 0
                };
                Check(await drAcceptService.ChangeMarketStateFromAdminPanel(drAccept, drMarket.Id),
                    "The admin accepts the disabled-template store out of review");
            }
            var drMessagesBeforeEnabledCycle = sender.Count("09100000011");
            await using (var drEnabledCycleDb = new WindowDbContext(options))
            {
                var drQueue = new SmsNotificationQueue(drEnabledCycleDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var drService = new SellerService(drEnabledCycleDb, null!, null!, sender, drQueue);
                var drEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1444444446", CompanyName = "شرکت قالب غیرفعال", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await drService.UpdateSellerPersonalInfoFromSellerPanel(drEdit, drOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A new edit after enabling starts an enabled review cycle");
            }
            Guid? drNewCycle;
            await using (var drNewCycleCheckDb = new WindowDbContext(options))
            {
                var drMarketRow = await drNewCycleCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == drMarket.Id);
                var drNewRows = await drNewCycleCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{drMarket.Id}:")
                        && row.EventKey != $"SellerReviewRequested:{drMarket.Id}:{drCycle:N}").ToListAsync();
                drNewCycle = drMarketRow.ReviewCycleId;
                Check(drNewCycle is not null && drNewCycle != drCycle, "Enabling and editing creates a new review cycle");
                Check(drNewRows.Count >= 1 && drNewRows.All(row => row.Status == SmsNotificationStatus.Pending),
                    "The new cycle creates pending rows with the enabled template");
            }
            await using (var drSendDb = new WindowDbContext(options))
            {
                var drQueue = new SmsNotificationQueue(drSendDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var drSent = await drQueue.DispatchAsync("worker-dr-enabled");
                Check(drSent >= 1, "Only the new cycle is dispatched after enabling");
                var drAllRows = await drSendDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{drMarket.Id}:")).ToListAsync();
                Check(drAllRows.Where(row => row.EventKey != $"SellerReviewRequested:{drMarket.Id}:{drNewCycle:N}")
                        .All(row => row.Status == SmsNotificationStatus.Disabled),
                    "Old disabled rows remain unsent after the new cycle is delivered");
                Check(drAllRows.Where(row => row.EventKey == $"SellerReviewRequested:{drMarket.Id}:{drNewCycle:N}")
                        .All(row => row.Status == SmsNotificationStatus.Sent),
                    "The new cycle rows are sent");
            }
            Check(sender.Count("09100000011") == drMessagesBeforeEnabledCycle + 1,
                "The enabled cycle adds exactly one message for the admin compared with the baseline");

            // A further edit in the new cycle reuses it and creates no extra rows.
            await using (var drRepeatDb = new WindowDbContext(options))
            {
                var drQueue = new SmsNotificationQueue(drRepeatDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var drService = new SellerService(drRepeatDb, null!, null!, sender, drQueue);
                var drEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1444444446", CompanyName = "شرکت قالب غیرفعال ۲", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await drService.UpdateSellerPersonalInfoFromSellerPanel(drEdit, drOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A repeat edit in the new enabled cycle succeeds");
            }
            await using (var drRepeatCheckDb = new WindowDbContext(options))
            {
                var drMarketRow = await drRepeatCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == drMarket.Id);
                var drNewRows = await drRepeatCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey == $"SellerReviewRequested:{drMarket.Id}:{drNewCycle:N}").ToListAsync();
                var drInfo = await drRepeatCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == drOwner.Id);
                Check(drInfo.CompanyName == "شرکت قالب غیرفعال ۲", "The repeat edit is stored");
                Check(drMarketRow.ReviewCycleId == drNewCycle && drNewRows.Count >= 1,
                    "The repeat edit reuses the new cycle without changing its row count");
            }

            // Enabled=true with an empty template also produces final unsent rows.
            var etOwner = CreateUser("09100001202", legacyPassword, confirmed: true);
            reviewDb.Users.Add(etOwner);
            await reviewDb.SaveChangesAsync();
            var etMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = etOwner.Id, MarketName = "فروشگاه قالب خالی بررسی", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(etMarket);
            await reviewDb.SaveChangesAsync();
            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = etOwner.Id, MarketId = etMarket.Id, NationalCode = "1555555555",
                CompanyName = "شرکت قالب خالی", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                PhotoOfBusinessLicense = "", PhotoOfNationalCode = "", CompanyLogo = ""
            });
            await reviewDb.SaveChangesAsync();
            var etEmptyTemplateConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "true",
                ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = ""
            }).Build();
            await using (var etDb = new WindowDbContext(options))
            {
                var etQueue = new SmsNotificationQueue(etDb, sender, etEmptyTemplateConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var etService = new SellerService(etDb, null!, null!, sender, etQueue);
                var etEdit = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1555555556", CompanyName = "شرکت قالب خالی", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
                };
                Check(await etService.UpdateSellerPersonalInfoFromSellerPanel(etEdit, etOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "An empty template still allows the profile edit to save");
            }
            await using (var etCheckDb = new WindowDbContext(options))
            {
                var etRows = await etCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{etMarket.Id}:")).ToListAsync();
                Check(etRows.Count >= 1 && etRows.All(row => row.Status == SmsNotificationStatus.Disabled),
                    "Enabled with an empty template creates final unsent rows");
            }

            // Image rollback and retry on the real profile edit.
            byte[] imageBytes;
            using (var image = new Image<Rgba32>(320, 240))
            using (var imageStream = new MemoryStream())
            {
                image.Save(imageStream, new PngEncoder());
                imageBytes = imageStream.ToArray();
            }

            IFormFile ProfileImage(string name) => new FormFile(new MemoryStream(imageBytes), 0, imageBytes.Length, "file", name)
            {
                Headers = new HeaderDictionary(),
                ContentType = "image/png"
            };

            // First explicit submission for an owner with no profile yet.
            var initialOwner = CreateUser("09100001903", legacyPassword, confirmed: true);
            reviewDb.Users.Add(initialOwner);
            await reviewDb.SaveChangesAsync();
            var initialMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = initialOwner.Id, MarketName = "فروشگاه اولین ارسال", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            reviewDb.Market.Add(initialMarket);
            await reviewDb.SaveChangesAsync();

            var initialModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "۰۹۸۷۶۵۴۳۲۱", CompanyName = "شرکت اولین ارسال", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                ImageOfNationalCode = ProfileImage("initial-national.png"),
                ImageOfBusinessLicense = ProfileImage("initial-license.png"),
                ImageCompanyLogo = ProfileImage("initial-logo.png")
            };
            await using (var initialDb = new WindowDbContext(options))
            {
                var initialQueue = new SmsNotificationQueue(initialDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var initialService = new SellerService(initialDb, null!, null!, sender, initialQueue);
                Check(await initialService.UpdateSellerPersonalInfoFromSellerPanel(initialModel, initialOwner.Id, submitForReview: true)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "The first submission creates the profile and succeeds without optional sections");
            }
            await using (var initialCheckDb = new WindowDbContext(options))
            {
                var initialProfile = await initialCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == initialOwner.Id);
                var checkedMarket = await initialCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == initialMarket.Id);
                var initialRows = await initialCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{initialMarket.Id}:")).ToListAsync();
                Check(initialProfile.CompanyName == "شرکت اولین ارسال"
                    && initialProfile.NationalCode == "0987654321"
                    && initialProfile.PhotoOfNationalCode != null
                    && initialProfile.PhotoOfBusinessLicense != null
                    && initialProfile.CompanyLogo != null,
                    "The first submission persists profile fields and all three documents");
                Check(checkedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && initialProfile.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The first submission moves the new profile to review");
                Check(checkedMarket.ReviewCycleId is not null && checkedMarket.ReviewSubmittedAtUtc is not null,
                    "The first submission stores a cycle and its explicit submission time");
                Check(initialRows.Count >= 1
                    && initialRows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "The first submission queues the admin review notification");
                Check(!await initialCheckDb.MarketLinks.AnyAsync(item => item.UserId == initialOwner.Id)
                    && !await initialCheckDb.MarketWorkSamle.AnyAsync(item => item.UserId == initialOwner.Id),
                    "Links and work samples are not required for the first submission");
            }

            Console.WriteLine("PASS: first explicit submission creates the profile without optional sections.");
            await using (var decisionDb = new WindowDbContext(options))
            {
                var decision = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation,
                    ActivationTariff = 0
                };
                var service = new SellerService(decisionDb, null!, null!, sender);
                Check(await service.ChangeMarketStateFromAdminPanel(decision, initialMarket.Id), "Zero-tariff approval succeeds");
                Check(!await service.ChangeMarketStateFromAdminPanel(decision, initialMarket.Id), "Repeated approval does not revert activation");
            }
            await using (var activatedDb = new WindowDbContext(options))
            {
                var period = await activatedDb.MarketChargeInfo.SingleAsync(item => !item.IsDelete && item.MarketId == initialMarket.Id);
                var activeState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount;
                Check(period.Price == 0 && period.CurrentAccountCharge && period.EndDate == period.StartDate.AddDays(30),
                    "Zero-tariff approval creates exactly one active 30-day period");
                Check(await activatedDb.Market.AnyAsync(item => item.Id == initialMarket.Id && item.MarketPersonalsInfoState == activeState)
                    && await activatedDb.MarketPersonalInfo.AnyAsync(item => item.MarketId == initialMarket.Id && item.MarketPersonalsInfoState == activeState),
                    "Market and profile are both activated");
            }
            Console.WriteLine("PASS: zero-tariff approval activates once and creates one free period.");
            var inactiveState = MarketPersonalsInfoState.DisAcctiveMarketAccount;
            var expiredAt = DateTime.Now.AddDays(-50);
            var nextSubscriptionYear = new DateTime(DateTime.Now.Year + 1, 1, 2);
            await using (var subscriptionDisplayDb = new WindowDbContext(options))
            {
                var period = await subscriptionDisplayDb.MarketChargeInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                period.EndDate = nextSubscriptionYear;
                subscriptionDisplayDb.MarketUser.Add(new MarketUsers { UserId = initialOwner.Id, MarketId = initialMarket.Id, RoleId = 4 });
                await subscriptionDisplayDb.SaveChangesAsync();

                var subscriptionDisplay = await new SellerService(subscriptionDisplayDb, null!, null!, sender)
                    .FillMarketChargeInfoViewModel(initialOwner.Id);
                Check(subscriptionDisplay?.ChargeEndsAt == nextSubscriptionYear
                    && subscriptionDisplay.DaysOfCharge == (int)Math.Ceiling((nextSubscriptionYear - DateTime.Now).TotalDays),
                    "Subscription display uses the full date across a year boundary");
            }

            await using (var expiredDb = new WindowDbContext(options))
            {
                var store = await expiredDb.Market.SingleAsync(item => item.Id == initialMarket.Id);
                var profile = await expiredDb.MarketPersonalInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                store.MarketPersonalsInfoState = profile.MarketPersonalsInfoState = inactiveState;
                store.ActivationTariff = 1500;
                var period = await expiredDb.MarketChargeInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                period.StartDate = expiredAt.AddDays(-30);
                period.EndDate = expiredAt;
                await expiredDb.SaveChangesAsync();
                var subscriptionDisplay = await new SellerService(expiredDb, null!, null!, sender)
                    .FillMarketChargeInfoViewModel(initialOwner.Id);
                Check(subscriptionDisplay?.DaysOfCharge == 0, "Expired coverage never shows positive remaining days");
            }

            var chargeFailure = new FailAfterLegacyChargeSaveInterceptor();
            var failingChargeOptions = new DbContextOptionsBuilder<WindowDbContext>()
                .UseSqlServer(connection)
                .AddInterceptors(chargeFailure)
                .Options;
            await using (var failingChargeDb = new WindowDbContext(failingChargeOptions))
            {
                var service = new SellerService(failingChargeDb, null!, null!, sender);
                try
                {
                    await service.ChargeAccount(initialMarket.Id, initialOwner.Id);
                    throw new InvalidOperationException("The legacy charge should have failed");
                }
                catch (InvalidOperationException ex) when (ex.Message == FailAfterLegacyChargeSaveInterceptor.Failure)
                {
                    Check(chargeFailure.Executed, "Failure was injected after writing the legacy charge");
                }
            }

            await using (var rolledBackDb = new WindowDbContext(options))
            {
                var store = await rolledBackDb.Market.SingleAsync(item => item.Id == initialMarket.Id);
                var profile = await rolledBackDb.MarketPersonalInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                Check(store.MarketPersonalsInfoState == inactiveState && profile.MarketPersonalsInfoState == inactiveState
                    && store.ActivationTariff == 1500, "Failed legacy charge rolls back both states and the tariff");
                Check(await rolledBackDb.MarketChargeInfo.CountAsync(item => item.MarketId == initialMarket.Id && !item.IsDelete) == 1,
                    "Failed legacy charge leaves no new period");
            }

            var renewalStartedAt = DateTime.Now;
            await using (var renewalDb = new WindowDbContext(options))
            {
                var service = new SellerService(renewalDb, null!, null!, sender);
                Check(await service.ChargeAccount(initialMarket.Id, initialOwner.Id), "Legacy renewal succeeds after rollback");
            }
            await using (var renewedDb = new WindowDbContext(options))
            {
                var store = await renewedDb.Market.SingleAsync(item => item.Id == initialMarket.Id);
                var profile = await renewedDb.MarketPersonalInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                var periods = await renewedDb.MarketChargeInfo.Where(item => item.MarketId == initialMarket.Id && !item.IsDelete)
                    .OrderBy(item => item.StartDate).ToListAsync();
                Check(store.MarketPersonalsInfoState == MarketPersonalsInfoState.ActiveMarketAccount
                    && profile.MarketPersonalsInfoState == store.MarketPersonalsInfoState && store.ActivationTariff == 0,
                    "Legacy renewal activates both records and clears the tariff");
                Check(periods.Count == 2 && periods[1].StartDate >= renewalStartedAt
                    && periods[1].StartDate == periods[1].CreateDate
                    && periods[1].EndDate == periods[1].StartDate.AddDays(30) && periods[1].Price == 1500,
                    "Renewal after a 50-day gap starts immediately and grants 30 days at the original tariff");
            }
            Console.WriteLine("PASS: legacy charge keeps store and profile states in sync and rolls back on failure.");

            await using (var quoteDb = new WindowDbContext(options))
            {
                var store = await quoteDb.Market.SingleAsync(item => item.Id == initialMarket.Id);
                var profile = await quoteDb.MarketPersonalInfo.SingleAsync(item => item.MarketId == initialMarket.Id);
                store.MarketPersonalsInfoState = profile.MarketPersonalsInfoState = inactiveState;
                store.ActivationTariff = 2500;
                foreach (var period in await quoteDb.MarketChargeInfo.Where(item => item.MarketId == initialMarket.Id).ToListAsync())
                    period.CurrentAccountCharge = false;
                await quoteDb.SaveChangesAsync();
            }

            const string renewalAuthority = "TSTSELLERRENEWAL";
            using (var handler = new OfflineFirstMonthGateway(2500, renewalAuthority))
            using (var client = new HttpClient(handler))
            {
                await using (var quoteDb = new WindowDbContext(options))
                {
                    var quote = await new SellerRenewalPayment(quoteDb, client).BeginAsync(initialOwner.Id, default);
                    Check(quote.GatewayUrl?.EndsWith(renewalAuthority, StringComparison.Ordinal) == true,
                        "Renewal creates a quote before redirecting");
                }

                handler.Settle = true;
                var renewalFailure = new FailAfterLegacyChargeSaveInterceptor();
                var failingRenewalOptions = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(connection)
                    .AddInterceptors(renewalFailure).Options;
                await using (var failureDb = new WindowDbContext(failingRenewalOptions))
                {
                    var payment = new SellerRenewalPayment(failureDb, client);
                    Check(await payment.VerifyAsync(initialMarket.Id, initialOwner.Id + 1, renewalAuthority, default) is null,
                        "Renewal rejects verification by a different owner");
                    try
                    {
                        await payment.VerifyAsync(initialMarket.Id, initialOwner.Id, renewalAuthority, default);
                        throw new InvalidOperationException("The renewal settlement should have failed");
                    }
                    catch (InvalidOperationException ex) when (ex.Message == FailAfterLegacyChargeSaveInterceptor.Failure)
                    {
                        Check(renewalFailure.Executed, "Failure was injected after writing settlement");
                    }
                }

                await using (var rollbackDb = new WindowDbContext(options))
                {
                    Check(await rollbackDb.MarketChargeInfo.CountAsync(item => item.MarketId == initialMarket.Id) == 2,
                        "Failed settlement leaves no extra renewal period");
                    Check(!await rollbackDb.Wallets.AnyAsync(item => item.UserId == initialOwner.Id && item.IsFinally),
                        "Failed settlement leaves no finalized financial entries");
                }

                handler.AlreadyVerified = true;
                await using (var retryDb = new WindowDbContext(options))
                {
                    var payment = new SellerRenewalPayment(retryDb, client);
                    Check(await payment.VerifyAsync(initialMarket.Id, initialOwner.Id, renewalAuthority, default) == "987654",
                        "Renewal recovers a gateway payment already verified before rollback");
                }
                await using (var replayDb = new WindowDbContext(options))
                {
                    Check(await new SellerRenewalPayment(replayDb, client)
                        .VerifyAsync(initialMarket.Id, initialOwner.Id, renewalAuthority, default) == "987654",
                        "Duplicate callback returns the original receipt");
                    Check(handler.Requests == 1 && handler.Verifications == 2,
                        "Replay does not contact the gateway again");
                    Check(await replayDb.MarketChargeInfo.CountAsync(item => item.MarketId == initialMarket.Id) == 3,
                        "Gateway retries create exactly one additional period");
                    Check(await replayDb.Wallets.CountAsync(item => item.UserId == initialOwner.Id && item.IsFinally && item.Price == 2500) == 2,
                        "Gateway retries finalize one deposit and one matching withdrawal");
                }
            }

            foreach (var payBeforeApproval in new[] { true, false })
            {
                var paymentOwner = CreateUser(payBeforeApproval ? "09100001951" : "09100001952", legacyPassword, confirmed: true);
                await using var scenarioDb = new WindowDbContext(options);
                scenarioDb.Users.Add(paymentOwner);
                await scenarioDb.SaveChangesAsync();
                var paymentMarket = new Window.Domain.Entities.Market.Market
                {
                    UserId = paymentOwner.Id,
                    MarketName = "First-month payment fixture",
                    FirstMonthTariff = 120000,
                    ReviewCycleId = Guid.NewGuid(),
                    ReviewSubmittedAtUtc = DateTime.UtcNow,
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                };
                scenarioDb.Market.Add(paymentMarket);
                await scenarioDb.SaveChangesAsync();
                var profile = new Window.Domain.Entities.Market.MarketPersonalInfo
                {
                    MarketId = paymentMarket.Id, UserId = paymentOwner.Id, MarketPersonalsInfoState = paymentMarket.MarketPersonalsInfoState,
                    CompanyName = "Fixture", PhotoOfBusinessLicense = "license.png", PhotoOfNationalCode = "id.png",
                    CompanyLogo = "logo.png", Resume = "Fixture", WorkAddress = "Fixture", PeriodTimesOfWork = "Fixture"
                };
                scenarioDb.MarketPersonalInfo.Add(profile);
                await scenarioDb.SaveChangesAsync();

                using var handler = new OfflineFirstMonthGateway(payBeforeApproval ? 120000 : 150000);
                using var gateway = new HttpClient(handler);
                var payment = new SellerFirstMonthPayment(scenarioDb, gateway);
                var review = new SellerService(scenarioDb, null!, null!, sender);
                var approval = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation,
                    RequirePendingReview = true, ExpectedReviewCycle = paymentMarket.ReviewCycleId, ActivationTariff = 150000
                };
                if (!payBeforeApproval)
                {
                    Check(await review.ChangeMarketStateFromAdminPanel(approval, paymentMarket.Id), "Unpaid approval accepts the seller-specific amount");
                    Check(SellerFirstMonth.IsApproved(paymentMarket) && paymentMarket.FirstMonthTariff == 150000,
                        "Unpaid paymentOwner stays approved and awaiting the adjusted first-month tariff");
                }

                Check((await payment.BeginAsync(paymentOwner.Id, default))?.EndsWith(OfflineFirstMonthGateway.Authority) == true,
                    "Payment start uses the persisted store tariff");
                Check(await payment.BeginAsync(paymentOwner.Id, default) is not null && handler.Requests == 1,
                    "Repeated start reuses the same authority");
                Check(!await payment.VerifyAsync(paymentMarket.Id, paymentOwner.Id + 1, OfflineFirstMonthGateway.Authority, default),
                    "Another account cannot verify the payment");
                Check(!await payment.VerifyAsync(paymentMarket.Id, paymentOwner.Id, "wrongAuthority", default),
                    "A different authority cannot verify the payment");
                handler.Settle = false;
                Check(!await payment.VerifyAsync(paymentMarket.Id, paymentOwner.Id, OfflineFirstMonthGateway.Authority, default)
                    && paymentMarket.FirstMonthPaymentReference == null, "A cancelled payment does not create a receipt");
                handler.Settle = true;
                Check(await payment.VerifyAsync(paymentMarket.Id, paymentOwner.Id, OfflineFirstMonthGateway.Authority, default),
                    "Provider verification records the payment");
                Check(await payment.VerifyAsync(paymentMarket.Id, paymentOwner.Id, OfflineFirstMonthGateway.Authority, default)
                    && handler.Verifications == 2, "A verified callback is idempotent");
                if (payBeforeApproval)
                {
                    Check(!await scenarioDb.MarketChargeInfo.AnyAsync(item => item.MarketId == paymentMarket.Id),
                        "Prepayment grants no coverage before approval");
                    var rejection = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                    {
                        MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected,
                        RejectedNote = "مدرک خوانا نیست", RequirePendingReview = true, ExpectedReviewCycle = paymentMarket.ReviewCycleId
                    };
                    Check(await review.ChangeMarketStateFromAdminPanel(rejection, paymentMarket.Id)
                        && paymentMarket.FirstMonthPaymentReference == "987654", "Rejection preserves a verified receipt");

                    // Move the existing test fixture through the resubmission state.
                    paymentMarket.ReviewCycleId = Guid.NewGuid();
                    paymentMarket.MarketPersonalsInfoState = profile.MarketPersonalsInfoState =
                        Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations;
                    await scenarioDb.SaveChangesAsync();
                    Check(!await review.ChangeMarketStateFromAdminPanel(approval, paymentMarket.Id), "A stale review cycle cannot approve a resubmission");
                    approval.ExpectedReviewCycle = paymentMarket.ReviewCycleId;
                    Check(await review.ChangeMarketStateFromAdminPanel(approval, paymentMarket.Id), "Approval consumes prepaid entitlement");
                    Check(paymentMarket.ActivationTariff == 150000, "Paid seller's reviewed amount is retained for renewal");
                }
                var period = await scenarioDb.MarketChargeInfo.SingleAsync(item => item.MarketId == paymentMarket.Id);
                Check(period.Price == (payBeforeApproval ? 120000 : 150000) && period.EndDate == period.StartDate.AddDays(30),
                    "Both event orders produce exactly one 30-day period at the verified amount");
                Check(paymentMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
                    && profile.MarketPersonalsInfoState == paymentMarket.MarketPersonalsInfoState, "Both states are activated together");
            }
            Console.WriteLine("PASS: first-month payment before or after approval, preserved receipt, cancellation, ownership and replay.");

            // The new explicit action is not available for active or approved stores.
            var blockedOwner = CreateUser("09100001904", legacyPassword, confirmed: true);
            reviewDb.Users.Add(blockedOwner);
            await reviewDb.SaveChangesAsync();
            var blockedMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = blockedOwner.Id, MarketName = "فروشگاه فعال بدون ارسال جدید", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(blockedMarket);
            await reviewDb.SaveChangesAsync();
            var listService = new SellerService(reviewDb, null!, null!, sender);
            var noProfileFilter = new Window.Domain.ViewModels.Admin.PersonalInfo.ListOfSellersInfoViewModel
            {
                MarketName = blockedMarket.MarketName,
                Mobile = blockedOwner.Mobile
            };
            var incompleteMarket = await reviewDb.Market.SingleAsync(item => item.Id == blockedMarket.Id);
            var originalMarketState = incompleteMarket.MarketPersonalsInfoState;
            incompleteMarket.MarketPersonalsInfoState =
                Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller;
            await reviewDb.SaveChangesAsync();
            noProfileFilter.MarketPersonalsInfoState = incompleteMarket.MarketPersonalsInfoState;
            await listService.FilterPersonalInfo(noProfileFilter);
            Check(noProfileFilter.Entities.Single() is { HasProfile: false } row
                && row.Market.Id == blockedMarket.Id && row.User.Id == blockedOwner.Id,
                "The admin list includes a matching incomplete store without a personal-info record");
            noProfileFilter.CountryId = 1;
            await listService.FilterPersonalInfo(noProfileFilter);
            Check(!noProfileFilter.Entities.Any(), "A location filter excludes stores with no profile");
            incompleteMarket.MarketPersonalsInfoState = originalMarketState;
            await reviewDb.SaveChangesAsync();

            reviewDb.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = blockedOwner.Id, MarketId = blockedMarket.Id, NationalCode = "1888888888",
                CompanyName = "شرکت فعال", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                PhotoOfBusinessLicense = "license.jpg", PhotoOfNationalCode = "national.jpg", CompanyLogo = "logo.jpg"
            });
            await reviewDb.SaveChangesAsync();
            var blockedModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1888888888", CompanyName = "شرکت فعال", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };
            await using (var blockedDb = new WindowDbContext(options))
            {
                var blockedService = new SellerService(blockedDb, null!, null!, sender, null);
                Check(await blockedService.UpdateSellerPersonalInfoFromSellerPanel(blockedModel, blockedOwner.Id, submitForReview: true)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.SubmissionNotAllowed,
                    "An active store cannot use the new WF-01 submission action");
            }
            await using (var acceptedDb = new WindowDbContext(options))
            {
                var acceptedMarket = await acceptedDb.Market.SingleAsync(item => item.Id == blockedMarket.Id);
                var acceptedProfile = await acceptedDb.MarketPersonalInfo.SingleAsync(item => item.UserId == blockedOwner.Id);
                acceptedMarket.MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation;
                acceptedProfile.MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation;
                await acceptedDb.SaveChangesAsync();
                var acceptedService = new SellerService(acceptedDb, null!, null!, sender, null);
                Check(await acceptedService.UpdateSellerPersonalInfoFromSellerPanel(blockedModel, blockedOwner.Id, submitForReview: true)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.SubmissionNotAllowed,
                    "An approved store cannot use the new WF-01 submission action");
            }
            await using (var blockedCheckDb = new WindowDbContext(options))
            {
                var blockedState = await blockedCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == blockedMarket.Id);
                Check(blockedState.ReviewCycleId is null && blockedState.ReviewSubmittedAtUtc is null,
                    "Rejected active/approved submission leaves no cycle or submission time");
                Check(!await blockedCheckDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey.StartsWith($"SellerReviewRequested:{blockedMarket.Id}:")),
                    "Rejected active/approved submission creates no review notification");
            }

            // Active/approved markets without a profile row must also reject before profile creation.
            foreach (var (mobile, state) in new[]
            {
                ("09100001905", Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount),
                ("09100001906", Window.Domain.Entities.Market.MarketPersonalsInfoState.AcceptedPersonalInformation)
            })
            {
                var noProfileOwner = CreateUser(mobile, legacyPassword, confirmed: true);
                reviewDb.Users.Add(noProfileOwner);
                await reviewDb.SaveChangesAsync();
                var noProfileMarket = new Window.Domain.Entities.Market.Market
                {
                    UserId = noProfileOwner.Id, MarketName = "فروشگاه بدون پروفایل " + mobile,
                    CreateDate = DateTime.Now, IsDelete = false,
                    MarketPersonalsInfoState = state
                };
                reviewDb.Market.Add(noProfileMarket);
                await reviewDb.SaveChangesAsync();

                await using var noProfileDb = new WindowDbContext(options);
                var noProfileService = new SellerService(noProfileDb, null!, null!, sender, null);
                var noProfileModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1777777777", CompanyName = "بدون پروفایل", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                    CountryId = countryId, StateId = stateId, CityId = cityId,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                    ImageOfNationalCode = ProfileImage("no-profile-national.png"),
                    ImageOfBusinessLicense = ProfileImage("no-profile-license.png"),
                    ImageCompanyLogo = ProfileImage("no-profile-logo.png")
                };
                Check(await noProfileService.UpdateSellerPersonalInfoFromSellerPanel(noProfileModel, noProfileOwner.Id, submitForReview: true)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.SubmissionNotAllowed,
                    $"A {state} store without a profile cannot use the WF-01 submission action");

                await using var noProfileCheckDb = new WindowDbContext(options);
                var checkedNoProfileMarket = await noProfileCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == noProfileMarket.Id);
                Check(!await noProfileCheckDb.MarketPersonalInfo.AnyAsync(item => item.UserId == noProfileOwner.Id)
                    && checkedNoProfileMarket.ReviewCycleId is null
                    && checkedNoProfileMarket.ReviewSubmittedAtUtc is null
                    && !await noProfileCheckDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey.StartsWith($"SellerReviewRequested:{noProfileMarket.Id}:")),
                    $"A {state} store without a profile creates no profile, cycle, time or notification");
            }

            Console.WriteLine("PASS: active/approved stores cannot use WF-01; automatic cycles store no explicit time.");
            Console.WriteLine("PASS: active/approved stores without a profile are rejected before profile creation.");

            // Focused early-review regression: draft save, link, modal work sample and the
            // shared video/cheque transition must not move a draft/rejected store.
            var earlyOwner = CreateUser("09100001907", legacyPassword, confirmed: true);
            reviewDb.Users.Add(earlyOwner);
            await reviewDb.SaveChangesAsync();
            var earlyMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = earlyOwner.Id, MarketName = "فروشگاه رگرسیون ورود زودهنگام", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
            };
            reviewDb.Market.Add(earlyMarket);
            await reviewDb.SaveChangesAsync();
            var earlyProfile = new Window.Domain.Entities.Market.MarketPersonalInfo
            {
                UserId = earlyOwner.Id, MarketId = earlyMarket.Id, NationalCode = "1666666666",
                CompanyName = "شرکت رگرسیون", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller,
                PhotoOfBusinessLicense = "license.jpg", PhotoOfNationalCode = "national.jpg", CompanyLogo = "logo.jpg"
            };
            reviewDb.MarketPersonalInfo.Add(earlyProfile);
            await reviewDb.SaveChangesAsync();
            var earlyQueue = new SmsNotificationQueue(reviewDb, sender, reviewConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
            var earlyService = new SellerService(reviewDb, null!, null!, sender, earlyQueue);
            var earlyModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1666666666", CompanyName = "شرکت رگرسیون ویرایش‌شده", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = countryId, StateId = stateId, CityId = cityId,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };
            Check(await earlyService.UpdateSellerPersonalInfoFromSellerPanel(earlyModel, earlyOwner.Id)
                == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                "Draft profile save succeeds without submission");
            Check(await earlyService.AddSellerLinksFromSeller(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksViewModel
                {
                    UserId = earlyOwner.Id, LinkTitle = "لینک رگرسیون", LinkValue = "https://example.test/regression"
                }) == Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksResult.Success,
                "Draft link save succeeds without submission");
            Check(await earlyService.AddSellerWorkSampleInModal(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerWorkSampleViewModel
                {
                    UserId = earlyOwner.Id, WorkSampleTitle = "نمونه‌کار رگرسیون", WorkSampleImage = "regression.jpg"
                }), "Draft modal work-sample save succeeds without submission");
            await earlyService.UpdateSellerStateAfterEditPersonalInfo(earlyOwner.Id);
            await using (var earlyCheckDb = new WindowDbContext(options))
            {
                var checkedMarket = await earlyCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == earlyMarket.Id);
                var checkedProfile = await earlyCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.Id == earlyProfile.Id);
                var reviewRows = await earlyCheckDb.SmsNotificationOutbox.AsNoTracking()
                    .Where(row => row.Kind == Window.Domain.Entities.Notification.SmsNotificationKind.SellerReviewRequestedAdmin
                        && row.EventKey.StartsWith($"SellerReviewRequested:{earlyMarket.Id}:"))
                    .ToListAsync();
                Check(checkedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && checkedProfile.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForCompleteInfoFromSeller
                    && checkedMarket.ReviewCycleId is null
                    && checkedMarket.ReviewSubmittedAtUtc is null
                    && reviewRows.Count == 0,
                    "Draft save, link, work sample and shared transition create no review state or Outbox row");
            }

            earlyMarket.MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected;
            earlyProfile.MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected;
            await reviewDb.SaveChangesAsync();
            earlyModel.CompanyName = "شرکت رگرسیون ردشده";
            Check(await earlyService.UpdateSellerPersonalInfoFromSellerPanel(earlyModel, earlyOwner.Id)
                == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                "Rejected draft save succeeds without submission");
            Check(await earlyService.AddSellerLinksFromSeller(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksViewModel
                {
                    UserId = earlyOwner.Id, LinkTitle = "لینک ردشده", LinkValue = "https://example.test/rejected"
                }) == Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerLinksResult.Success,
                "Rejected link save succeeds without submission");
            Check(await earlyService.AddSellerWorkSampleInModal(new Window.Domain.ViewModels.Seller.PersonalInfo.AddSellerWorkSampleViewModel
                {
                    UserId = earlyOwner.Id, WorkSampleTitle = "نمونه‌کار ردشده", WorkSampleImage = "rejected.jpg"
                }), "Rejected modal work-sample save succeeds without submission");
            await earlyService.UpdateSellerStateAfterEditPersonalInfo(earlyOwner.Id);
            await using (var rejectedCheckDb = new WindowDbContext(options))
            {
                var checkedMarket = await rejectedCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == earlyMarket.Id);
                var checkedProfile = await rejectedCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.Id == earlyProfile.Id);
                var reviewRows = await rejectedCheckDb.SmsNotificationOutbox.AsNoTracking()
                    .Where(row => row.Kind == Window.Domain.Entities.Notification.SmsNotificationKind.SellerReviewRequestedAdmin
                        && row.EventKey.StartsWith($"SellerReviewRequested:{earlyMarket.Id}:"))
                    .ToListAsync();
                Check(checkedMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected
                    && checkedProfile.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.Rejected
                    && checkedMarket.ReviewCycleId is null
                    && checkedMarket.ReviewSubmittedAtUtc is null
                    && reviewRows.Count == 0,
                    "Rejected draft save, link, work sample and shared transition create no review state or Outbox row");
            }
            Console.WriteLine("PASS: draft/rejected auto-save paths create no review state or Outbox rows.");

            async Task CreateImageStoreAsync(ulong userId, ulong marketId, string previousLogo)
            {
                File.WriteAllBytes(Path.Combine(sellerMainPath, previousLogo), imageBytes);
                File.WriteAllBytes(Path.Combine(sellerThumbPath, previousLogo), imageBytes);
                await using var db = new WindowDbContext(options);
                db.MarketPersonalInfo.Add(new Window.Domain.Entities.Market.MarketPersonalInfo
                {
                    UserId = userId, MarketId = marketId, NationalCode = "1777777777",
                    CompanyName = "شرکت تصویر", Resume = "رزومه", PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                    CountryId = 1, StateId = 2, CityId = 3,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                    CompanyLogo = previousLogo, PhotoOfBusinessLicense = "", PhotoOfNationalCode = ""
                });
                await db.SaveChangesAsync();
            }

            // The same image must pass the real upload path when the interceptor is off.
            var imageBaselineOwner = CreateUser("09100001301", legacyPassword, confirmed: true);
            reviewDb.Users.Add(imageBaselineOwner);
            await reviewDb.SaveChangesAsync();
            var imageBaselineMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = imageBaselineOwner.Id, MarketName = "فروشگاه تصویر پایه", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(imageBaselineMarket);
            await reviewDb.SaveChangesAsync();
            await CreateImageStoreAsync(imageBaselineOwner.Id, imageBaselineMarket.Id, "image-base-old.png");
            await using (var imageBaselineDb = new WindowDbContext(options))
            {
                var imageBaselineQueue = new SmsNotificationQueue(imageBaselineDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var service = new SellerService(imageBaselineDb, null!, null!, sender, imageBaselineQueue);
                var model = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    NationalCode = "1777777777", CompanyName = "شرکت تصویر", Resume = "رزومه",
                    PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = 1, StateId = 2, CityId = 3,
                    SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                    ImageCompanyLogo = ProfileImage("image-base-new.png")
                };
                Check(await service.UpdateSellerPersonalInfoFromSellerPanel(model, imageBaselineOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A conventional 320x240 image passes the real upload path");
            }

            // Failure scenario with a fresh image store.
            var imageOwner = CreateUser("09100001302", legacyPassword, confirmed: true);
            reviewDb.Users.Add(imageOwner);
            await reviewDb.SaveChangesAsync();
            var imageMarket = new Window.Domain.Entities.Market.Market
            {
                UserId = imageOwner.Id, MarketName = "فروشگاه تصویر خطا", CreateDate = DateTime.Now,
                IsDelete = false,
                MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
            };
            reviewDb.Market.Add(imageMarket);
            await reviewDb.SaveChangesAsync();
            await CreateImageStoreAsync(imageOwner.Id, imageMarket.Id, "image-old.png");

            var imageInterceptor = new FailOutboxSaveInterceptor();
            var imageOptions = new DbContextOptionsBuilder<WindowDbContext>()
                .UseSqlServer(connection)
                .AddInterceptors(imageInterceptor)
                .Options;
            var failingImageModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1777777778", CompanyName = "شرکت تصویر", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = 1, StateId = 2, CityId = 3,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                ImageCompanyLogo = ProfileImage("image-new.png")
            };
            Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul? imageResult = null;
            var imageThrew = false;
            await using (var imageFailingDb = new WindowDbContext(imageOptions))
            {
                var imageFailingQueue = new SmsNotificationQueue(imageFailingDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var service = new SellerService(imageFailingDb, null!, null!, sender, imageFailingQueue);
                try
                {
                    imageResult = await service.UpdateSellerPersonalInfoFromSellerPanel(failingImageModel, imageOwner.Id);
                }
                catch (InvalidOperationException ex) when (ex.Message == "injected outbox failure")
                {
                    imageThrew = true;
                }
            }
            Check(imageInterceptor.Executed, "The outbox interceptor executed for the image scenario");
            Check(imageThrew, "The injected outbox failure is rethrown per the current contract");
            await using (var imageCheckDb = new WindowDbContext(options))
            {
                var info = await imageCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == imageOwner.Id);
                var imageFailingMarket = await imageCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == imageMarket.Id);
                var rows = await imageCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{imageMarket.Id}:")).ToListAsync();
                Check(info.NationalCode == "1777777777" && info.CompanyLogo == "image-old.png",
                    "The failed image edit keeps the previous profile value and image name");
                Check(info.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
                    && imageFailingMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount
                    && imageFailingMarket.ReviewCycleId is null && rows.Count == 0,
                    "The failed image edit rolls back states, cycle and outbox");
            }
            Check(File.Exists(Path.Combine(sellerMainPath, "image-old.png"))
                && new FileInfo(Path.Combine(sellerMainPath, "image-old.png")).Length > 0
                && File.Exists(Path.Combine(sellerThumbPath, "image-old.png")),
                "The previous image and thumbnail remain readable after the failure");
            Check(!File.Exists(Path.Combine(sellerMainPath, "image-new.png"))
                && !File.Exists(Path.Combine(sellerThumbPath, "image-new.png")),
                "The failed attempt leaves no new image or thumbnail");
            Check(Directory.GetFiles(sellerMainPath).Select(Path.GetFileName).All(name => name is not "image-new.png")
                && Directory.GetFiles(sellerThumbPath).Select(Path.GetFileName).All(name => name is not "image-new.png"),
                "No residual new image exists in either directory");

            imageInterceptor.Fail = false;
            var retryImageModel = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
            {
                NationalCode = "1777777778", CompanyName = "شرکت تصویر", Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس", CountryId = 1, StateId = 2, CityId = 3,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC,
                ImageCompanyLogo = ProfileImage("image-new.png")
            };
            await using (var imageRetryDb = new WindowDbContext(imageOptions))
            {
                var imageRetryQueue = new SmsNotificationQueue(imageRetryDb, sender, reviewConfig, clock,
                    NullLogger<SmsNotificationQueue>.Instance, scopeFactory);
                var service = new SellerService(imageRetryDb, null!, null!, sender, imageRetryQueue);
                Check(await service.UpdateSellerPersonalInfoFromSellerPanel(retryImageModel, imageOwner.Id)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "The image retry succeeds with the interceptor off");
            }
            await using (var imageRetryCheckDb = new WindowDbContext(options))
            {
                var info = await imageRetryCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == imageOwner.Id);
                var imageRetryMarket = await imageRetryCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == imageMarket.Id);
                var rows = await imageRetryCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{imageMarket.Id}:")).ToListAsync();
                Check(info.CompanyLogo is not null && info.CompanyLogo != "image-old.png" && info.NationalCode == "1777777778",
                    "The retry stores the new image name and profile value");
                Check(File.Exists(Path.Combine(sellerMainPath, info.CompanyLogo!))
                    && File.Exists(Path.Combine(sellerThumbPath, info.CompanyLogo!))
                    && new FileInfo(Path.Combine(sellerMainPath, info.CompanyLogo!)).Length > 0,
                    "The new image and thumbnail exist after the retry");
                Check(!File.Exists(Path.Combine(sellerMainPath, "image-old.png"))
                    && !File.Exists(Path.Combine(sellerThumbPath, "image-old.png")),
                    "The previous image is removed only after the successful commit");
                Check(imageRetryMarket.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && rows.Count >= 1 && rows.GroupBy(row => row.RecipientMobile).All(group => group.Count() == 1),
                    "The retry creates one review row per recipient");
            }
        }

        Console.WriteLine("PASS: seller registration baseline, concurrency, no-admin and rollback checks.");
    }

    // Real migration upgrade from the schema before the SMS-notification changes.
    var upgradeConnection = new SqlConnectionStringBuilder
    {
        DataSource = server,
        InitialCatalog = "Panjerehyab_UpgradeTest_" + Guid.NewGuid().ToString("N"),
        IntegratedSecurity = true,
        TrustServerCertificate = true
    }.ConnectionString;
    var upgradeOptions = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(upgradeConnection).Options;
    try
    {
        await using (var upgradeDb = new WindowDbContext(upgradeOptions))
        {
            var migrator = upgradeDb.GetService<IMigrator>();
            await migrator.MigrateAsync("20261123040330_AddInquiryItemRequestKey");

            await upgradeDb.Database.ExecuteSqlRawAsync("""
                INSERT INTO [Users] ([Mobile],[Username],[Password],[EmailActivationCode],[CreateDate],[IsAdmin],[IsDelete],[IsBan],[BanForTicket],[WalletBalance],[IsMobileConfirm],[MobileActivationCode])
                VALUES (N'09100002001', N'09100002001', N'x', N'upgrade-1', SYSUTCDATETIME(), 0, 0, 0, 0, 0, 1, N'111111'),
                       (N'09100002002', N'09100002002', N'x', N'upgrade-2', SYSUTCDATETIME(), 0, 0, 0, 0, 0, 1, N'222222');
                DECLARE @u1 DECIMAL(20,0) = (SELECT [Id] FROM [Users] WHERE [Mobile] = N'09100002001');
                DECLARE @u2 DECIMAL(20,0) = (SELECT [Id] FROM [Users] WHERE [Mobile] = N'09100002002');
                INSERT INTO [Market] ([UserId],[MarketName],[MarketPersonalsInfoState],[ActivationTariff],[CreateDate],[IsDelete])
                VALUES (@u1, N'فروشگاه فعال تاریخی', 4, 0, SYSUTCDATETIME(), 0),
                       (@u2, N'فروشگاه در انتظار تاریخی', 2, 0, SYSUTCDATETIME(), 0);
                DECLARE @m1 DECIMAL(20,0) = (SELECT [Id] FROM [Market] WHERE [UserId] = @u1);
                DECLARE @m2 DECIMAL(20,0) = (SELECT [Id] FROM [Market] WHERE [UserId] = @u2);
                INSERT INTO [MarketPersonalInfo] ([UserId],[MarketId],[NationalCode],[CompanyName],[Resume],[PeriodTimesOfWork],[WorkAddress],[SellerType],[MarketPersonalsInfoState],[IsDelete],[CreateDate],[PhotoOfBusinessLicense],[PhotoOfNationalCode],[CompanyLogo])
                VALUES (@u1, @m1, -2147483648, N'شرکت تاریخی فعال', N'رزومه', N'8-16', N'آدرس', 0, 4, 0, SYSUTCDATETIME(), N'', N'', N''),
                       (@u2, @m2, 1234567891, N'شرکت تاریخی در انتظار', N'رزومه', N'8-16', N'آدرس', 0, 2, 0, SYSUTCDATETIME(), N'', N'', N'');
                """);

            await migrator.MigrateAsync();

            await using var upgradeCheck = new WindowDbContext(upgradeOptions);
            var markets = await upgradeCheck.Market.AsNoTracking()
                .Where(item => !item.IsDelete && (item.MarketName == "فروشگاه فعال تاریخی" || item.MarketName == "فروشگاه در انتظار تاریخی"))
                .ToListAsync();
            Check(markets.Count == 2, "The historical stores survive the notification migrations");
            var historicalCodes = await upgradeCheck.MarketPersonalInfo.AsNoTracking().Select(row => row.NationalCode).ToListAsync();
            Check(historicalCodes.Contains("-2147483648") && historicalCodes.Contains("1234567891"),
                "Migration preserves the exact decimal representation even for an invalid legacy Int32 value");
            Check(markets.All(item => item.SellerRegistrationNotifiedAtUtc is not null),
                "The registration baseline marker is applied to historical stores");
            Check(markets.All(item => item.ReviewCycleId is not null),
                "The review-cycle baseline is applied to historical stores");
            Check(!await upgradeCheck.SmsNotificationOutbox.AnyAsync(), "No historical outbox row is created by the migration");
            var applied = await upgradeCheck.Database
                .SqlQueryRaw<string>("SELECT [MigrationId] AS [Value] FROM [__EFMigrationsHistory]").ToListAsync();
            foreach (var expected in new[]
            {
                "20261125132913_AddSmsNotificationOutbox",
                "20261129123509_AddSellerRegistrationNotificationState",
                "20261129235233_BaselineSellerRegistrationNotifications",
                "20261130003506_AddSellerReviewCycle",
                "20261227090000_StoreSellerNationalCodeAsText"
            })
                Check(applied.Contains(expected), $"The migration {expected} is recorded");

            // Post-upgrade: re-confirming a historical store creates no registration notification.
            var registrationConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SmsNotifications:SellerRegisteredAdmin:Enabled"] = "true",
                ["SmsNotifications:SellerRegisteredAdmin:Template"] = OfflineSms.SellerRegistrationTemplate
            }).Build();
            var historicalActive = markets.Single(item => item.MarketName == "فروشگاه فعال تاریخی");
            var postQueue = new SmsNotificationQueue(upgradeCheck, sender, registrationConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, null!);
            var postMarketService = new Window.Application.Services.Services.MarketService(upgradeCheck, postQueue);
            var postUserService = new UserService(new ConfigurationBuilder().Build(), new UserRepository(upgradeCheck),
                null!, upgradeCheck, null!, null!, sender, postMarketService, postQueue);
            var reconfirm = new Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeViewModel
            {
                Mobile = "09100002001",
                MobileActiveCode = "111111"
            };
            await postUserService.ActiveUserMobile(reconfirm);
            await upgradeCheck.SaveChangesAsync();
            Check(!await upgradeCheck.SmsNotificationOutbox.AnyAsync(row => row.EventKey == $"SellerRegistered:{historicalActive.Id}"),
                "Re-confirming a historical store creates no registration notification");

            // Historical waiting store: no-change/edit in the baseline cycle, admin accept, then a new cycle.
            var historicalWaiting = markets.Single(item => item.MarketName == "فروشگاه در انتظار تاریخی");
            await upgradeCheck.Database.ExecuteSqlRawAsync($"""
                INSERT INTO [States] ([Title],[UniqueName],[ParentId],[CreateDate],[IsDelete]) VALUES (N'Iran', N'upg-country', NULL, SYSUTCDATETIME(), 0);
                DECLARE @co DECIMAL(20,0) = SCOPE_IDENTITY();
                INSERT INTO [States] ([Title],[UniqueName],[ParentId],[CreateDate],[IsDelete]) VALUES (N'Upg State', N'upg-state', @co, SYSUTCDATETIME(), 0);
                DECLARE @st DECIMAL(20,0) = SCOPE_IDENTITY();
                INSERT INTO [States] ([Title],[UniqueName],[ParentId],[CreateDate],[IsDelete]) VALUES (N'Upg City', N'upg-city', @st, SYSUTCDATETIME(), 0);
                DECLARE @ci DECIMAL(20,0) = SCOPE_IDENTITY();
                UPDATE [MarketPersonalInfo] SET [CountryId] = @co, [StateId] = @st, [CityId] = @ci WHERE [UserId] = {historicalWaiting.UserId};
                INSERT INTO [Users] ([Mobile],[Username],[Password],[EmailActivationCode],[CreateDate],[IsAdmin],[IsDelete],[IsBan],[BanForTicket],[WalletBalance],[IsMobileConfirm],[MobileActivationCode])
                VALUES (N'09100002003', N'09100002003', N'x', N'upgrade-admin', SYSUTCDATETIME(), 1, 0, 0, 0, 0, 1, N'333333');
                """);
            var upgradeLocations = await upgradeCheck.States.AsNoTracking()
                .Where(item => item.UniqueName.StartsWith("upg-")).ToListAsync();
            var upgCountry = upgradeLocations.Single(item => item.UniqueName == "upg-country");
            var upgState = upgradeLocations.Single(item => item.UniqueName == "upg-state");
            var upgCity = upgradeLocations.Single(item => item.UniqueName == "upg-city");
            var upgBaselineCycle = historicalWaiting.ReviewCycleId;
            var upgReviewConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SmsNotifications:SellerReviewRequestedAdmin:Enabled"] = "true",
                ["SmsNotifications:SellerReviewRequestedAdmin:Template"] = OfflineSms.SellerReviewRequestedTemplate
            }).Build();
            var upgQueue = new SmsNotificationQueue(upgradeCheck, sender, upgReviewConfig, clock,
                NullLogger<SmsNotificationQueue>.Instance, null!);

            Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel UpgModel(string nationalCode, string company) => new()
            {
                NationalCode = nationalCode, CompanyName = company, Resume = "رزومه",
                PeriodTimesOfWork = "8-16", WorkAddress = "آدرس",
                CountryId = upgCountry.Id, StateId = upgState.Id, CityId = upgCity.Id,
                SellerType = Window.Domain.Enums.SellerType.SellerType.UPC
            };

            await using (var upgNoChangeDb = new WindowDbContext(upgradeOptions))
            {
                var service = new SellerService(upgNoChangeDb, null!, null!, sender,
                    new SmsNotificationQueue(upgNoChangeDb, sender, upgReviewConfig, clock,
                        NullLogger<SmsNotificationQueue>.Instance, null!));
                Check(await service.UpdateSellerPersonalInfoFromSellerPanel(UpgModel("1234567891", "شرکت تاریخی در انتظار"), historicalWaiting.UserId)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A no-change save on the historical waiting store succeeds");
            }
            await using (var upgNoChangeCheckDb = new WindowDbContext(upgradeOptions))
            {
                var market = await upgNoChangeCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == historicalWaiting.Id);
                var rows = await upgNoChangeCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{historicalWaiting.Id}:")).ToListAsync();
                Check(market.ReviewCycleId == upgBaselineCycle && rows.Count == 0
                    && market.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The no-change save keeps the historical state, cycle and zero messages");
            }

            await using (var upgEditDb = new WindowDbContext(upgradeOptions))
            {
                var service = new SellerService(upgEditDb, null!, null!, sender,
                    new SmsNotificationQueue(upgEditDb, sender, upgReviewConfig, clock,
                        NullLogger<SmsNotificationQueue>.Instance, null!));
                Check(await service.UpdateSellerPersonalInfoFromSellerPanel(UpgModel("1234567892", "شرکت تاریخی در انتظار"), historicalWaiting.UserId)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A real edit in the historical baseline cycle succeeds");
            }
            await using (var upgEditCheckDb = new WindowDbContext(upgradeOptions))
            {
                var market = await upgEditCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == historicalWaiting.Id);
                var rows = await upgEditCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{historicalWaiting.Id}:")).ToListAsync();
                Check(market.ReviewCycleId == upgBaselineCycle && rows.Count == 0,
                    "The historical baseline cycle edit creates no new cycle or message");
            }

            await using (var upgAcceptDb = new WindowDbContext(upgradeOptions))
            {
                var service = new SellerService(upgAcceptDb, null!, null!, sender, null);
                var accept = new Window.Domain.ViewModels.Seller.PersonalInfo.ListOfPersonalInfoViewModel
                {
                    MarketPersonalsInfoState = Window.Domain.Entities.Market.MarketPersonalsInfoState.ActiveMarketAccount,
                    ActivationTariff = 0
                };
                Check(await service.ChangeMarketStateFromAdminPanel(accept, historicalWaiting.Id),
                    "The admin accepts the historical waiting store");
            }
            await using (var upgNewCycleDb = new WindowDbContext(upgradeOptions))
            {
                var service = new SellerService(upgNewCycleDb, null!, null!, sender,
                    new SmsNotificationQueue(upgNewCycleDb, sender, upgReviewConfig, clock,
                        NullLogger<SmsNotificationQueue>.Instance, null!));
                Check(await service.UpdateSellerPersonalInfoFromSellerPanel(UpgModel("9876543210", "شرکت تاریخی در انتظار"), historicalWaiting.UserId)
                    == Window.Domain.ViewModels.Seller.PersonalInfo.UpdateSellerPersonalInfoResul.Success,
                    "A real edit after admin approval starts a new cycle");
            }
            await using (var upgNewCycleCheckDb = new WindowDbContext(upgradeOptions))
            {
                var market = await upgNewCycleCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == historicalWaiting.Id);
                var info = await upgNewCycleCheckDb.MarketPersonalInfo.AsNoTracking().SingleAsync(item => item.UserId == historicalWaiting.UserId);
                var rows = await upgNewCycleCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey.StartsWith($"SellerReviewRequested:{historicalWaiting.Id}:")).ToListAsync();
                var newRows = rows.Where(row => row.EventKey != $"SellerReviewRequested:{historicalWaiting.Id}:{upgBaselineCycle:N}").ToList();
                Check(market.ReviewCycleId is not null && market.ReviewCycleId != upgBaselineCycle
                    && info.NationalCode == "9876543210"
                    && info.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations
                    && market.MarketPersonalsInfoState == Window.Domain.Entities.Market.MarketPersonalsInfoState.WaitingForConfirmPersonalInformations,
                    "The post-approval edit returns to review with a new cycle");
                Check(newRows.Count == 1 && newRows[0].RecipientMobile == "09100002003",
                    "The new cycle creates exactly one row for the eligible admin");
            }

            // A brand-new store after the upgrade notifies once after mobile confirmation.
            const string freshMobile = "09100002004";
            var freshRegistration = new Window.Domain.ViewModels.User.Authentication.RegisterUserViewModel
            {
                Mobile = freshMobile, Password = "fresh-pass", RePassword = "fresh-pass",
                AccountType = Window.Domain.ViewModels.User.Authentication.AccountType.Seller,
                MarketName = "فروشگاه تازه پس از ارتقا"
            };
            Check(await postUserService.RegisterUserAsync(freshRegistration)
                == Window.Domain.ViewModels.User.Authentication.RegisterUserResponse.Success,
                "A new seller registers through the real service after the upgrade");

            ulong freshUserId;
            ulong freshMarketId;
            string freshActivationCode;
            await using (var freshBeforeDb = new WindowDbContext(upgradeOptions))
            {
                var freshUser = await freshBeforeDb.Users.AsNoTracking().SingleAsync(item => item.Mobile == freshMobile);
                var freshMarket = await freshBeforeDb.Market.AsNoTracking().SingleAsync(item => item.UserId == freshUser.Id && !item.IsDelete);
                freshUserId = freshUser.Id;
                freshMarketId = freshMarket.Id;
                freshActivationCode = freshUser.MobileActivationCode;
                Check(!freshUser.IsMobileConfirm, "The new seller is unconfirmed before the code");
                Check(await freshBeforeDb.MarketUser.AnyAsync(item => item.MarketId == freshMarket.Id && item.UserId == freshUser.Id),
                    "The new store ownership link exists before confirmation");
                Check(!await freshBeforeDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey == $"SellerRegistered:{freshMarket.Id}"),
                    "No registration notification exists before mobile confirmation");
                Check(!await freshBeforeDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey.StartsWith("SellerRegistered:")
                        && row.RecipientMobile == "09100002003" && row.EventKey.Contains(freshMarket.Id.ToString())),
                    "The admin notification stays out of the request before confirmation");
            }

            var freshConfirm = new Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeViewModel
            {
                Mobile = freshMobile,
                MobileActiveCode = freshActivationCode
            };
            Check(await postUserService.ActiveUserMobile(freshConfirm)
                == Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeResult.Success,
                "The new seller mobile is confirmed through the real service");

            await using (var freshCheckDb = new WindowDbContext(upgradeOptions))
            {
                var freshUser = await freshCheckDb.Users.AsNoTracking().SingleAsync(item => item.Id == freshUserId);
                var freshMarket = await freshCheckDb.Market.AsNoTracking().SingleAsync(item => item.Id == freshMarketId);
                var rows = await freshCheckDb.SmsNotificationOutbox
                    .Where(row => row.EventKey == $"SellerRegistered:{freshMarketId}").ToListAsync();
                Check(freshUser.IsMobileConfirm, "The new seller is confirmed after the code");
                Check(freshMarket.SellerRegistrationNotifiedAtUtc is not null,
                    "The one-time registration marker is recorded for the new store");
                Check(rows.Count == 1 && rows[0].RecipientMobile == "09100002003"
                    && rows[0].Status == SmsNotificationStatus.Pending,
                    "Exactly one pending registration row exists for the eligible admin");
                Check(sender.Count("09100002003") == 0,
                    "The admin notification is not sent during registration or confirmation");
            }

            var freshRepeat = new Window.Domain.ViewModels.Site.Account.ActiveMobileByActivationCodeViewModel
            {
                Mobile = freshMobile,
                MobileActiveCode = freshActivationCode
            };
            await postUserService.ActiveUserMobile(freshRepeat);
            await using (var freshRepeatDb = new WindowDbContext(upgradeOptions))
            {
                var repeatRows = await freshRepeatDb.SmsNotificationOutbox
                    .Where(row => row.EventKey == $"SellerRegistered:{freshMarketId}").ToListAsync();
                Check(repeatRows.Count == 1, "A repeated confirmation creates no second registration row");
                Check(!await freshRepeatDb.SmsNotificationOutbox.AnyAsync(row => row.EventKey.StartsWith("SellerRegistered:")
                        && row.EventKey != $"SellerRegistered:{freshMarketId}" && row.RecipientMobile == "09100002003"),
                    "Historical stores keep no new registration rows");
            }
            // The down migration must refuse an otherwise valid new code outside the old Int32 range.
            var downBlocked = false;
            try
            {
                await migrator.MigrateAsync("20261207200943_AddSellerFirstMonthPayment");
            }
            catch (SqlException error) when (error.Number == 51000)
            {
                downBlocked = true;
            }
            Check(downBlocked, "NationalCode rollback rejects unrepresentable new values");
            await using (var rollbackCheckDb = new WindowDbContext(upgradeOptions))
            {
                Check(await rollbackCheckDb.MarketPersonalInfo.AnyAsync(row => row.NationalCode == "9876543210"),
                    "Rejected rollback keeps the new code and text schema intact");
                await rollbackCheckDb.Database.ExecuteSqlRawAsync(
                    "UPDATE [MarketPersonalInfo] SET [NationalCode] = N'0123456789' WHERE [NationalCode] = N'9876543210'");
            }
            downBlocked = false;
            try
            {
                await migrator.MigrateAsync("20261207200943_AddSellerFirstMonthPayment");
            }
            catch (SqlException error) when (error.Number == 51000)
            {
                downBlocked = true;
            }
            Check(downBlocked, "NationalCode rollback rejects a leading zero even within the old numeric range");
            await using (var rollbackCheckDb = new WindowDbContext(upgradeOptions))
            {
                Check(await rollbackCheckDb.MarketPersonalInfo.AnyAsync(row => row.NationalCode == "0123456789"),
                    "Rejected rollback preserves the leading zero");
                // Restore a representable synthetic fixture only; never perform this correction in production.
                await rollbackCheckDb.Database.ExecuteSqlRawAsync(
                    "UPDATE [MarketPersonalInfo] SET [NationalCode] = N'1234567893' WHERE [NationalCode] = N'0123456789'");
            }
            await migrator.MigrateAsync("20261207200943_AddSellerFirstMonthPayment");
            await migrator.MigrateAsync();
            await using (var roundTripCheckDb = new WindowDbContext(upgradeOptions))
                Check(await roundTripCheckDb.MarketPersonalInfo.AnyAsync(row => row.NationalCode == "-2147483648")
                    && await roundTripCheckDb.MarketPersonalInfo.AnyAsync(row => row.NationalCode == "1234567893"),
                    "Representable historical values round-trip through Down and Up without alteration");

            Console.WriteLine("PASS: real migration upgrade preserves historical stores with baselines and no outbox.");
        }
    }
    finally
    {
        await using var cleanup = new WindowDbContext(upgradeOptions);
        await cleanup.Database.EnsureDeletedAsync();
    }

    await NotificationCompletionChecks.RunAsync(options);
    if (!dbOnly)
        await HttpChecks.RunAsync(options, sender, clock);
    else
        Console.WriteLine("SKIP: HTTP and browser checks (db-only mode)");
    Console.WriteLine(dbOnly
        ? "PASS: DB/outbox/registration checks (HTTP and browser not run)."
        : "PASS: SQL migration, legacy normalization, disputed mobiles, admin and ordinary SMS sign-in, replay, concurrency, cooldown, failures and HTTP flow.");
}
finally
{
    await fixture.Database.EnsureDeletedAsync();
    Environment.SetEnvironmentVariable("WINDOW_SELLER_INFO_PATH", previousSellerMain);
    Environment.SetEnvironmentVariable("WINDOW_SELLER_INFO_THUMB_PATH", previousSellerThumb);
    Environment.SetEnvironmentVariable("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", previousSellerPrivate);
    try
    {
        if (Directory.Exists(sellerFilesRoot))
            Directory.Delete(sellerFilesRoot, recursive: true);
    }
    catch
    {
    }
}

Task<SmsLoginSendResult> Send(string mobile, Guid? previous = null) =>
    InContext(s => s.SendAsync(mobile, previous, default));

Task<User?> Verify(string mobile, SmsLoginSendResult challenge, string code) =>
    InContext(async s => (await s.VerifyAsync(mobile, challenge.ChallengeId!.Value, code, default)).Account);

async Task<T> InContext<T>(Func<SmsLoginService, Task<T>> action)
{
    await using var db = new WindowDbContext(options);
    return await action(new SmsLoginService(db, sender, protector, clock));
}

static User CreateUser(string mobile, string password, bool confirmed) => new()
{
    Mobile = mobile,
    Username = mobile,
    Password = password,
    IsMobileConfirm = confirmed,
    MobileActivationCode = "123456",
    EmailActivationCode = Guid.NewGuid().ToString("N"),
    ExpireMobileSMSDateTime = DateTime.Now
};

static string DifferentFrom(string code) => code == "000000" ? "111111" : "000000";

static void Check(bool result, string description)
{
    if (!result)
        throw new InvalidOperationException(description);
}

sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan duration) => _now += duration;
}

sealed class FailAfterLegacyChargeSaveInterceptor : SaveChangesInterceptor
{
    public const string Failure = "injected failure after writing the legacy charge";
    public bool Executed { get; private set; }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Executed = true;
        throw new InvalidOperationException(Failure);
    }
}

sealed class FailOutboxSaveInterceptor : SaveChangesInterceptor
{
    public bool Fail { get; set; } = true;
    public bool Executed { get; set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Fail && eventData.Context is not null
            && eventData.Context.ChangeTracker.Entries<SmsNotificationOutbox>().Any(entry => entry.State == EntityState.Added))
        {
            Executed = true;
            throw new InvalidOperationException("injected outbox failure");
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

sealed class OfflineSms : ISMSService
{
    public const string SellerRegistrationTemplate = "SellerRegisteredAdmin-Test";
    public const string SellerReviewRequestedTemplate = "SellerReviewRequestedAdmin-Test";
    private readonly ConcurrentDictionary<string, ConcurrentQueue<string>> _messages = new();
    public string? RejectedMobile { get; set; }
    public TaskCompletionSource<bool>? Started { get; set; }
    public TaskCompletionSource<bool>? Hold { get; set; }

    public string Code(string mobile) => _messages[mobile].Last();
    public int Count(string mobile) => _messages.TryGetValue(mobile, out var codes) ? codes.Count : 0;

    public async Task<SendResult?> SendLookupSMS(string receptor, string token, string? token2, string? token3, string template)
    {
        Started?.TrySetResult(true);
        if (Hold is not null)
            await Hold.Task;

        if (template == "Wellcoming")
            return new SendResult { Messageid = 1, Status = 1 };

        if (template == "Register")
        {
            if (token.Length is < 4 or > 6 || !token.All(char.IsAsciiDigit))
                throw new InvalidOperationException("Unexpected provider payload.");
        }
        else if (template is SellerRegistrationTemplate or SellerReviewRequestedTemplate)
        {
            // Store id plus store name; independent from the OTP contract.
            if (token.Length is < 1 or > 20 || !token.All(char.IsAsciiDigit) || string.IsNullOrWhiteSpace(token2))
                throw new InvalidOperationException("Unexpected seller notification payload.");
        }
        else
        {
            throw new InvalidOperationException("Unexpected provider payload.");
        }

        _messages.GetOrAdd(receptor, _ => new()).Enqueue(token);
        return receptor == RejectedMobile ? null : new SendResult { Messageid = 1, Status = 1 };
    }

    public Task<SendResult?> SendSimpleSMS(string receptor, string message) => throw new NotSupportedException();
}

sealed class OfflineFirstMonthGateway(int amount, string authority = "TSTSELLERFIRSTMONTH") : HttpMessageHandler
{
    public const string Authority = "TSTSELLERFIRSTMONTH";
    public bool Settle { get; set; }
    public bool AlreadyVerified { get; set; }
    public int Requests { get; private set; }
    public int Verifications { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        if (payload.RootElement.GetProperty("amount").GetInt32() != amount)
            throw new InvalidOperationException("The first-month quote differs from the expected amount.");
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        if (request.RequestUri!.AbsolutePath.EndsWith("/request.json", StringComparison.Ordinal))
        {
            Requests++;
            response.Content = new StringContent("{\"data\":{\"code\":100,\"authority\":\"" + authority + "\"}}");
        }
        else
        {
            Verifications++;
            response.Content = new StringContent(Settle ? (AlreadyVerified ? "{\"data\":{\"code\":101,\"ref_id\":987654}}" : "{\"data\":{\"code\":100,\"ref_id\":987654}}") : "{\"data\":[],\"errors\":{\"code\":-51}}");
        }
        return response;
    }
}