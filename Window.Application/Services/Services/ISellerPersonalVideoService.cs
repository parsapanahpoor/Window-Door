using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Window.Application.Extensions;
using Window.Application.Security;
using Window.Application.Services.Interfaces;
using Window.Application.StticTools;
using Window.Data.Context;
using Window.Domain.Entities.MarketInfo;
using Window.Domain.Interfaces;
using Window.Domain.ViewModels.Seller.PersonalInfo;
namespace Window.Application.Services.Services;
public class SellerPersonalVideoService(ISellerPersonalVideoRepository repository, WindowDbContext db, ISmsNotificationQueue queue) : ISellerPersonalVideoService
{
    public Task<AddOrEditSellerPersonalVideoDTO?> FillAddOrEditSellerPersonalVideoDTO(ulong userId) => repository.FillAddOrEditSellerPersonalVideoDTO(userId);
    public async Task<bool> EditSellerPersonalVideo(ulong userId, AddOrEditSellerPersonalVideoDTO model, IFormFile? Image)
    {
        var title = model.Title?.Trim();
        var attachment = model.AttachmentFileName?.Trim();
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(attachment) || Path.GetFileName(attachment) != attachment) return false;
        if (Image != null && !Image.IsImage()) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (!await db.Market.AnyAsync(m => m.UserId == userId && !m.IsDelete)) return false;
        var video = await db.SelersPersonalVideos.FirstOrDefaultAsync(v => v.UserId == userId && !v.IsDelete);
        if (model.Id.HasValue && (video == null || video.Id != model.Id.Value)) return false;
        if (video != null && video.Title == title && video.Videos == attachment && Image == null) return true;
        if (video?.Videos != attachment && !File.Exists(Path.Combine(FilePaths.SellerPersonalVideoAttachmentFilesServerPath, attachment))) return false;
        var previousImage = video?.BanerImage;
        string? newImage = null;
        try
        {
            if (video == null)
            {
                video = new SelersPersonalVideos { UserId = userId, CreateDate = DateTime.Now };
                db.SelersPersonalVideos.Add(video);
            }
            if (Image != null)
            {
                newImage = Guid.NewGuid() + Path.GetExtension(Image.FileName);
                Image.AddImageToServer(newImage, FilePaths.SellerPersonalVideoAttachmentFilesImageServer, 400, 300, FilePaths.SellerPersonalVideoAttachmentFilesImagePathThumbServer);
                video.BanerImage = newImage;
            }
            video.Title = title;
            video.Videos = attachment;
            await SellerReviewTransition.ApplyAsync(db, queue, userId);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            if (newImage != null) TryDeleteImage(newImage);
            throw;
        }
        // Old attachments may be shared by existing records; retain them until separately collected.
        if (newImage != null && !string.IsNullOrEmpty(previousImage)) TryDeleteImage(previousImage);
        return true;
    }
    private static void TryDeleteImage(string name)
    {
        try { name.DeleteImage(FilePaths.SellerPersonalVideoAttachmentFilesImageServer, FilePaths.SellerPersonalVideoAttachmentFilesImagePathThumbServer); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
