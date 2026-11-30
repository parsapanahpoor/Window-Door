using Microsoft.EntityFrameworkCore;
using Window.Data.Context;
using Window.Domain.Entities.Account;

namespace Window.Application.Services.Services;

public static class AdminRecipients
{
    public const string AdminRoleUniqueName = "Admin";

    public static async Task<List<(ulong Id, string Mobile)>> GetEligibleAsync(
        WindowDbContext db, CancellationToken cancellationToken = default)
    {
        // Both the assignment and the role itself must be active.
        var adminRoleIds = await db.UserRoles.AsNoTracking()
            .Where(assignment => !assignment.IsDelete
                && !assignment.Role.IsDelete
                && assignment.Role.RoleUniqueName == AdminRoleUniqueName)
            .Select(assignment => assignment.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var admins = await db.Users.AsNoTracking()
            .Where(user => !user.IsDelete && !user.IsBan && user.IsMobileConfirm
                && !EF.Property<bool>(user, MobileLoginKey.Excluded)
                && (user.IsAdmin || adminRoleIds.Contains(user.Id)))
            .Select(user => new { user.Id, user.Mobile })
            .ToListAsync(cancellationToken);

        return admins
            .Select(admin => new { admin.Id, Mobile = MobileNumber.Normalize(admin.Mobile) })
            .Where(admin => admin.Mobile is not null)
            .GroupBy(admin => admin.Mobile!)
            .Select(group => group.OrderBy(admin => admin.Id).First())
            .Select(admin => (admin.Id, admin.Mobile!))
            .ToList();
    }
}
