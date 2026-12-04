using CRM.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Window.Application.Services.Services;
using Window.Application.Services;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Brand;
using Window.Domain.ViewModels.User;

var dbName = "Panjerehyab_BrandRoleTest_" + Guid.NewGuid().ToString("N");
var connection = $@"Server=localhost\MSSQLSERVER2022;Database={dbName};Integrated Security=True;TrustServerCertificate=True";
var options = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(connection).Options;
await using var db = new WindowDbContext(options);
try
{
    await db.Database.MigrateAsync();
    var admin = new Role { Title = "Admin", RoleUniqueName = "Admin" };
    var seller = new Role { Title = "Seller", RoleUniqueName = "Seller" };
    var user = new User { Username = "Fixture", Mobile = "09100000871", Password = "fixture",
        EmailActivationCode = "fixture", MobileActivationCode = "fixture", IsMobileConfirm = true };
    db.AddRange(admin, seller, user);
    await db.SaveChangesAsync();
    db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = admin.Id });
    await db.SaveChangesAsync();
    UserService Service(WindowDbContext context) => new(new ConfigurationBuilder().Build(),
        new UserRepository(context), null!, context, null!, null!, null!, new MarketService(context));
    EditUserViewModel Edit(List<ulong>? roles, string name = "Fixture") => new()
        { Id = user.Id, Username = name, Mobile = user.Mobile, UserRoles = roles };
    foreach (var selection in new List<ulong>?[] { null, new() })
    {
        await using var editDb = new WindowDbContext(options);
        Check(await Service(editDb).EditUser(Edit(selection), null!) == EditUserResult.Success, "Empty role edit succeeds");
        await using var verify = new WindowDbContext(options);
        Check(!await verify.UserRoles.AnyAsync(x => x.UserId == user.Id && !x.IsDelete), "Last role removal persists after reload");
        verify.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = admin.Id });
        await verify.SaveChangesAsync();
    }
    await using (var editDb = new WindowDbContext(options))
        Check(await Service(editDb).EditUser(Edit(new() { seller.Id, seller.Id }, "Updated"), null!) == EditUserResult.Success, "Role replacement succeeds");
    await using (var verify = new WindowDbContext(options))
    {
        Check(await verify.UserRoles.CountAsync(x => x.UserId == user.Id && !x.IsDelete) == 1 &&
            await verify.UserRoles.AnyAsync(x => x.UserId == user.Id && x.RoleId == seller.Id), "Replace and dedupe roles");
        Check((await verify.Users.SingleAsync(x => x.Id == user.Id)).Username == "Updated", "Profile persisted with roles");
    }
    var injected = new FailRoleSave();
    var failing = new DbContextOptionsBuilder<WindowDbContext>().UseSqlServer(connection).AddInterceptors(injected).Options;
    await using (var editDb = new WindowDbContext(failing))
    {
        try { await Service(editDb).EditUser(Edit(null, "Must rollback"), null!); throw new Exception("Injection did not fire"); }
        catch (InvalidOperationException ex) when (ex.Message == "Injected role save failure") { }
    }
    await using (var verify = new WindowDbContext(options))
    {
        Check(injected.Executed && (await verify.Users.SingleAsync(x => x.Id == user.Id)).Username == "Updated", "Failed edit rolls profile back");
        Check(await verify.UserRoles.AnyAsync(x => x.UserId == user.Id && x.RoleId == seller.Id), "Failed edit preserves roles");
    }
    User Account(string name, string mobile, bool isAdmin = false) => new()
    {
        Username = name, Mobile = mobile, IsAdmin = isAdmin, Password = "fixture",
        EmailActivationCode = "fixture", MobileActivationCode = "fixture",
        CreateDate = new DateTime(2020, 1, 1).AddDays(int.Parse(mobile[^2..]))
    };
    var flagAdmin = Account("FlagAdmin", "09100000872", true);
    var removedAdmin = Account("RemovedAdmin", "09100000873");
    var multi = Account("MultiRole", "09100000874");
    var ordinary = Account("Ordinary", "09100000875");
    var retired = new Role { Title = "Retired", RoleUniqueName = "Retired", IsDelete = true };
    db.AddRange(flagAdmin, removedAdmin, multi, ordinary, retired);
    await db.SaveChangesAsync();
    db.UserRoles.AddRange(
        new UserRole { UserId = removedAdmin.Id, RoleId = admin.Id, IsDelete = true },
        new UserRole { UserId = multi.Id, RoleId = admin.Id },
        new UserRole { UserId = multi.Id, RoleId = admin.Id },
        new UserRole { UserId = multi.Id, RoleId = seller.Id },
        new UserRole { UserId = ordinary.Id, RoleId = retired.Id });
    await db.SaveChangesAsync();
    var repository = new UserRepository(db);
    var allUsers = await repository.FilterUsers(new FilterUserViewModel());
    Check(allUsers.AllEntitiesCount == 5, "No role selection preserves the complete list");
    var admins = await repository.FilterUsers(new FilterUserViewModel { RoleId = admin.Id });
    Check(admins.AllEntitiesCount == 2 && admins.Entities.Select(x => x.Id).OrderBy(x => x)
        .SequenceEqual(new[] { flagAdmin.Id, multi.Id }.OrderBy(x => x)), "Admin filter includes IsAdmin and active assignment, excludes removed assignment and duplicates");
    var sellers = await repository.FilterUsers(new FilterUserViewModel { RoleId = seller.Id });
    Check(sellers.AllEntitiesCount == 2 && sellers.Entities.Any(x => x.Id == user.Id) && sellers.Entities.Any(x => x.Id == multi.Id), "Seller filter includes multi-role users once");
    var combined = await repository.FilterUsers(new FilterUserViewModel { RoleId = seller.Id, Username = "Multi", Mobile = "874" });
    Check(combined.AllEntitiesCount == 1 && combined.Entities.Single().Id == multi.Id, "Role composes with username and mobile filters");
    foreach (var invalidRole in new[] { retired.Id, ulong.MaxValue })
        Check((await repository.FilterUsers(new FilterUserViewModel { RoleId = invalidRole })).AllEntitiesCount == 0, "Deleted or unknown role has no matches");
    var page1 = await repository.FilterUsers(new FilterUserViewModel { RoleId = admin.Id, TakeEntity = 1, Page = 1 });
    var page2 = await repository.FilterUsers(new FilterUserViewModel { RoleId = admin.Id, TakeEntity = 1, Page = 2 });
    Check(page1.AllEntitiesCount == 2 && page2.AllEntitiesCount == 2 && page1.Entities.Count() == 1 &&
        page2.Entities.Count() == 1 && page1.Entities.Single().Id != page2.Entities.Single().Id, "Role filter applies before count and pagination");
    Console.WriteLine("PASS: admin role filtering, IsAdmin, removed roles, combined filters and pagination.");

    db.MainBrands.AddRange(
        new MainBrand { BrandName = "Aluminium", Alominum = true },
        new MainBrand { BrandName = "UPVC", UPVC = true },
        new MainBrand { BrandName = "Hardware", Yaragh = true },
        new MainBrand { BrandName = "Multi", UPVC = true, Alominum = true },
        new MainBrand { BrandName = "Deleted", UPVC = true, IsDelete = true });
    await db.SaveChangesAsync();
    Check(!await db.BrandCategories.AnyAsync(), "Category table is empty");
    var brands = new BrandService(db);
    var groups = (await brands.FillShopProductsBrandDTO(default(CancellationToken)))!;
    Check(groups.Count == 3 && groups.Select(x => x.Group.Title).SequenceEqual(new[] { "آلومینیوم", "UPVC", "یراق UPVC و آلومینیوم" }), "Exactly three fixed groups");
    Check(groups.Select(x => x.MainBrands.Count).SequenceEqual(new[] { 2, 2, 1 }), "Group by flags including multi-type brand");
    Check(groups.All(x => x.MainBrands.All(b => !b.IsDelete)), "Deleted brands excluded");
    var searched = (await brands.FillShopProductsBrandDTO(" Multi ", default))!;
    Check(searched.Sum(g => g.MainBrands.Count) == 2 && searched.SelectMany(g => g.MainBrands).All(x => x.BrandName == "Multi"), "Search uses flags and normalized search text");
    var menu = (await brands.FillShopBrandsDTOForSiteSideBar(default))!;
    Check(menu.Count == 3 && menu.Zip(groups).All(pair => pair.First.ShopBrands.Select(x => x.ShopBrandId).SequenceEqual(pair.Second.MainBrands.Select(x => x.Id))), "Site and product groups agree");
    using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
    try { await brands.FillShopProductsBrandDTO(cancelled.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { }
    Console.WriteLine("PASS: role removal/replacement/rollback; brand type grouping/search/menu/cancellation with empty category table.");
}
finally { await db.Database.EnsureDeletedAsync(); }

static void Check(bool success, string message) { if (!success) throw new Exception(message); Console.WriteLine("PASS: " + message); }
sealed class FailRoleSave : SaveChangesInterceptor
{
    public bool Executed { get; private set; }
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<UserRole>().Any(e => e.State == EntityState.Deleted))
        { Executed = true; throw new InvalidOperationException("Injected role save failure"); }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
