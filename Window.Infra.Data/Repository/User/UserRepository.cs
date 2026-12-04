using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Window.Data.Context;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Wallet;
using Window.Domain.Interfaces;
using Window.Domain.ViewModels.Admin.Wallet;
using Window.Domain.ViewModels.Common;
using Window.Domain.ViewModels.User;
using Window.Domain.ViewModels.User.Account;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using Window.Domain.ViewModels.Seller.ShopOrder;

namespace CRM.Data.Repository
{
    public class UserRepository : IUserRepository
    {
        #region constructor

        private readonly WindowDbContext _context;

        public UserRepository(WindowDbContext context)
        {
            _context = context;
        }

        #endregion

        #region General Methods 

        public async Task<string?> Get_UserMobile_ByUserId(ulong userId , CancellationToken cancellation)
        {
            return await _context.Users
                                 .AsNoTracking()
                                 .Where(p => !p.IsDelete &&
                                        p.Id == userId)
                                 .Select(p => p.Mobile)
                                 .FirstOrDefaultAsync();
        }

        #endregion

        #region user

        //Create Wallet Without Calculate
        public async Task CreateWalletWithoutCalculate(Wallet wallet)
        {
            await _context.Wallets.AddAsync(wallet);
            await _context.SaveChangesAsync();
        }

        public Task<EditProfileViewModel?> GetUserProfileForEditAsync(ulong userId)
        {
            return Task.FromResult(_context.Users
                .Where(u => u.Id == userId)
                .Select(u => new EditProfileViewModel
                {
                    Username = u.Username,
                    Mobile = u.Mobile,
                    AvatarName = u.Avatar,
                    ShopName = u.ShopName
                }).FirstOrDefault());
        }

        public Task<bool> IsUserActive(string email)
        {
            return Task.FromResult(_context.Users.Any(u => u.Mobile == email && u.IsMobileConfirm));
        }

        public Task<bool> IsUserExist(ulong userId)
        {
            return Task.FromResult(_context.Users.Any(u => u.Id == userId));
        }

        public Task<bool> IsEmailExist(string email)
        {
            return Task.FromResult(_context.Users.Any(u => u.Mobile == email));
        }

        public Task<bool> IsMobileExist(string mobile)
        {
            return Task.FromResult(_context.Users.Any(u => u.Mobile == mobile));
        }

        public Task<bool> IsPasswordValid(string email, string password)
        {
            return Task.FromResult(_context.Users.Any(u => u.Mobile == email && u.Password == password));
        }

        public async Task CreateUser(User user)
        {
            await _context.Users.AddAsync(user);
            await SaveChanges();

        }

        public async Task EditUser(User user, ulong userId)
        {
            var editedUser = await GetUserById(userId);
            _context.Users.Update(editedUser);
            await SaveChanges();

        }

        public async Task<User?> GetUserByEmail(string email)
        {
            return await _context.Users.FirstOrDefaultAsync(u => u.Mobile == email);
        }

        public async Task<User?> GetUniqueMobileCodeAccountAsync(string normalizedMobile)
        {
            var matches = await _context.Users
                .Where(u => EF.Property<string>(u, MobileLoginKey.Name) == normalizedMobile)
                .Select(u => new { User = u, Excluded = EF.Property<bool>(u, MobileLoginKey.Excluded) })
                .Take(2)
                .ToListAsync();

            return matches.Count == 1 && !matches[0].Excluded ? matches[0].User : null;
        }

        public async Task<FilterUserViewModel> FilterUsers(FilterUserViewModel filter)
        {
            var query = _context.Users
                .Include(u => u.UserRoles)
                .OrderByDescending(p=> p.CreateDate)
                .AsQueryable();

            #region order

            switch (filter.OrderType)
            {
                case FilterUserViewModel.FilterUserOrderType.CreateDate_DES:
                    query = query.OrderByDescending(u => u.CreateDate);
                    break;
                case FilterUserViewModel.FilterUserOrderType.CreateDate_ASC:
                    query = query.OrderBy(u => u.CreateDate);
                    break;
            }

            #endregion

            #region filter

            if (filter.RoleId.HasValue)
            {
                var roleId = filter.RoleId.Value;
                query = query.Where(user => _context.Roles.Any(role =>
                    !role.IsDelete && role.Id == roleId &&
                    ((role.RoleUniqueName == "Admin" && user.IsAdmin) ||
                     _context.UserRoles.Any(assignment => !assignment.IsDelete &&
                         assignment.UserId == user.Id && assignment.RoleId == role.Id))));
            }

            if ((!string.IsNullOrEmpty(filter.Email)))
            {
                query = query.Where(u => u.Mobile.Contains(filter.Mobile));
            }
            if ((!string.IsNullOrEmpty(filter.Mobile)))
            {
                query = query.Where(u => u.Mobile.Contains(filter.Mobile));
            }
            if ((!string.IsNullOrEmpty(filter.Username)))
            {
                query = query.Where(u => u.Username.Contains(filter.Username));
            }

            if (!string.IsNullOrEmpty(filter.FromDate))
            {
                var spliteDate = filter.FromDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime fromDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate >= fromDate);
            }

            if (!string.IsNullOrEmpty(filter.ToDate))
            {
                var spliteDate = filter.ToDate.Split('/');
                int year = int.Parse(spliteDate[0]);
                int month = int.Parse(spliteDate[1]);
                int day = int.Parse(spliteDate[2]);
                DateTime toDate = new DateTime(year, month, day, new PersianCalendar());

                query = query.Where(s => s.CreateDate <= toDate);
            }

            #endregion

            #region paging

            await filter.Paging(query);

            #endregion

            return filter;
        }

        public async Task<FilterUserViewModel> FilterUsersForSellerPanel(FilterUserViewModel filter , ulong masterId)
        {
            #region Get Market

            var market = await _context.Market.FirstOrDefaultAsync(p => !p.IsDelete && p.UserId == masterId);

            #endregion

            var query = _context.MarketUser.Include(p=>p.User)
                .Where(p=> !p.IsDelete && p.MarketId == market.Id)
                .Select(p=> p.User)
                .AsQueryable();

            #region order

            switch (filter.OrderType)
            {
                case FilterUserViewModel.FilterUserOrderType.CreateDate_ASC:
                    query = query.OrderBy(u => u.CreateDate);
                    break;
                case FilterUserViewModel.FilterUserOrderType.CreateDate_DES:
                    query = query.OrderByDescending(u => u.CreateDate);
                    break;
            }

            #endregion

            #region filter

            if ((!string.IsNullOrEmpty(filter.Email)))
            {
                query = query.Where(u => u.Mobile.Contains(filter.Mobile));
            }
            if ((!string.IsNullOrEmpty(filter.Mobile)))
            {
                query = query.Where(u => u.Mobile.Contains(filter.Mobile));
            }
            if ((!string.IsNullOrEmpty(filter.Username)))
            {
                query = query.Where(u => u.Username.Contains(filter.Username));
            }

            #endregion

            #region paging

            await filter.Paging(query);

            #endregion

            return filter;
        }

        public async Task<User?> GetUserById(ulong userId)
        {
            return await _context.Users.SingleOrDefaultAsync(u => u.Id == userId);
        }

        public async Task<bool> RemoveUserById(ulong userId)
        {
            var removedUser = await GetUserById(userId);

            if (removedUser == null)
            {
                return false;
            }

            removedUser.IsDelete = true;
            _context.Update(removedUser);
            await SaveChanges();
            return true;
        }

        public List<User> GetAllUsers()
        {
            return _context.Users.Where(u => !u.IsDelete).ToList();
        }

        #endregion

        #region Site Side 

        public async Task<Window.Domain.ViewModels.Site.Shop.ShopProduct.Seller?> FillSeller(ulong userId ,
                                                                                             CancellationToken cancellation)
        {
            return await _context.Users
                                 .AsNoTracking()
                                 .Where(p=> !p.IsDelete &&
                                        p.Id == userId)
                                 .Select(p=> new Window.Domain.ViewModels.Site.Shop.ShopProduct.Seller()
                                 {
                                     SellerUserId = userId,
                                     Username = p.Username
                                 })
                                 .FirstOrDefaultAsync();
        }

        #endregion

        #region Seller Side

        public async Task<SellerInformations?> Fill_SellerInformations(ulong sellerUserId , 
                                                                      CancellationToken cancellation)
        {
            return await _context.Users
                                 .AsNoTracking()
                                 .Where(p => !p.IsDelete &&
                                        p.Id == sellerUserId)
                                 .Select(p => new SellerInformations()
                                 {
                                     SellerId = sellerUserId,
                                     SellerName = p.Username,
                                     SellerUserAvatar = p.Avatar
                                 })
                                 .FirstOrDefaultAsync();
        }

        #endregion

        #region save changes

        public async Task SaveChanges()
        {
            await _context.SaveChangesAsync();
        }

        #endregion
    }
}
