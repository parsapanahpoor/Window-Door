using Microsoft.EntityFrameworkCore;
using Window.Application.Services.Interfaces;
using Window.Application.Services.Services;
using Window.Data.Context;
using Window.Domain.Entities.Market;
namespace Window.Application.CQRS.SellerPanel.SellerChequeInfo.Command.AddOrEditSellerChequeInfo;
public record AddOrEditSellerChqueInfoCommandHandler(WindowDbContext Db, ISmsNotificationQueue Queue)
    : IRequestHandler<AddOrEditSellerChqueInfoCommand, bool>
{
    public async Task<bool> Handle(AddOrEditSellerChqueInfoCommand request, CancellationToken cancellationToken)
    {
        try { return await SaveAsync(request, cancellationToken); }
        catch (Exception ex) when (ex.GetBaseException() is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            Db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task<bool> SaveAsync(AddOrEditSellerChqueInfoCommand request, CancellationToken cancellationToken)
    {
        if (request.CountOfCheque < 0 || request.SellerMaximumDays < 0) return false;
        await using var transaction = await Db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        if (!await Db.Market.AnyAsync(m => m.UserId == request.SellerUserId && !m.IsDelete, cancellationToken)) return false;
        var info = await Db.SellerChequeInfos.FirstOrDefaultAsync(i => i.SellerUserId == request.SellerUserId && !i.IsDelete, cancellationToken);
        if (info != null && info.CountOfCheque == request.CountOfCheque && info.HasLimitation == request.HasLimitation && info.SellerMaximumDays == request.SellerMaximumDays) return true;
        if (info == null)
        {
            info = new Window.Domain.Entities.Market.SellerChequeInfo { SellerUserId = request.SellerUserId, CreateDate = DateTime.Now };
            Db.SellerChequeInfos.Add(info);
        }
        info.CountOfCheque = request.CountOfCheque;
        info.HasLimitation = request.HasLimitation;
        info.SellerMaximumDays = request.SellerMaximumDays;
        await SellerReviewTransition.ApplyAsync(Db, Queue, request.SellerUserId, cancellationToken);
        await Db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
