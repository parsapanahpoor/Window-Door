using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Window.Application.StticTools
{
    public static class FilePaths
    {
        #region Site

        public static string SiteFarsiName = "Windows";
        public static string SiteAddress = "https://panjerehyab.com";
        public static string merchant = "8f5510c9-10bd-4eb6-a3e2-2795a2f36edf";

        public static readonly string SiteLogo = "/content/images/site/logo/main/";
        public static readonly string SiteLogoServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/site/logo/main/");

        public static readonly string DefaultSiteLogo = "/content/images/site/logo/default/logo.png";
        public static readonly string SiteLogoThumb = "/content/images/site/logo/thumb/";
        public static readonly string SiteLogoThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/site/logo/thumb/");

        public static readonly string EmailBanner = "/content/images/site/emailBanner/main/";
        public static readonly string EmailBannerServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/site/emailBanner/main/");

        public static readonly string EmailBannerThumb = "/content/images/site/emailBanner/thumb/";
        public static readonly string EmailBannerThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/site/emailBanner/thumb/");

        #endregion

        #region UserAvatar

        public static readonly string UserAvatarPath = "/content/images/user/main/";
        public static readonly string UserAvatarPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/user/main/");

        public static readonly string UserAvatarPathThumb = "/content/images/user/thumb/";
        public static readonly string UserAvatarPathThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/user/thumb/");

        public static readonly string DefaultUserAvatar = "/content/images/user/DefaultAvatar.png";

        #endregion

        #region Seller

        public static readonly string DefaultSellerInfoImage = "/content/images/SellerInfo/ImageNotFound.png";
        public static string SellerInfoOriginimage = "/content/images/SellerInfo/main/";
        public static readonly string SellerInfoPathServer = ResolveSellerPath("WINDOW_SELLER_INFO_PATH", "wwwroot/content/images/SellerInfo/main/");
        public static readonly string SellerInfoPathThumbServer = ResolveSellerPath("WINDOW_SELLER_INFO_THUMB_PATH", "wwwroot/content/images/SellerInfo/thumb/");

        // Sensitive identity documents must never be written beneath wwwroot.
        public static string SellerPrivateDocumentPathServer
        {
            get
            {
                var path = Path.GetFullPath(ResolveSellerPath("WINDOW_SELLER_PRIVATE_DOCUMENT_PATH", "App_Data/SellerDocuments"));
                var webRoot = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
                var relative = Path.GetRelativePath(webRoot, path);
                if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidOperationException("Seller identity documents cannot be stored under the web root.");
                return path;
            }
        }

        private static string ResolveSellerPath(string variable, string relative)
        {
            // Test runners can redirect seller image storage to an isolated directory.
            var configured = Environment.GetEnvironmentVariable(variable);
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Directory.GetCurrentDirectory(), relative)
                : configured;
        }

        public static string SellerInfoPath = "/content/images/SellerInfo/main/";
        public static string SellerInfoThumbimage = "/content/images/SellerInfo/thumb/";

        #endregion

        #region Article

        public static readonly string DefaultArticleImage = "/content/images/Article/default.jpg";
        public static string ArticleOriginimage = "/content/images/Article/origin/";
        public static string ArticleThumbimage = "/content/images/Article/thumb/";
        public static string DefaultArticleThumbimage = "/content/images/Article/thumb/default.jpg";
        public static readonly string ArticleImageOriginPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Article/origin/");
        public static readonly string ArticleImageThumbPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Article/thumb/");

        #endregion

        #region Brand

        public static readonly string DefaultBrandImage = "/content/images/Brand/default.jpg";
        public static string BrandOriginimage = "/content/images/Brand/origin/";
        public static string BrandThumbimage = "/content/images/Brand/thumb/";
        public static string DefaultBrandThumbimage = "/content/images/Brand/thumb/default.jpg";
        public static readonly string BrandImageOriginPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Brand/origin/");
        public static readonly string BrandImageThumbPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Brand/thumb/");

        #endregion

        #region Sample

        public static readonly string DefaultSampleImage = "/content/images/Sample/default.jpg";
        public static string SampleOriginimage = "/content/images/Sample/origin/";
        public static string SampleThumbimage = "/content/images/Sample/thumb/";
        public static string DefaultSampleThumbimage = "/content/images/Sample/thumb/default.jpg";
        public static readonly string SampleImageOriginPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Sample/origin/");
        public static readonly string SampleImageThumbPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Sample/thumb/");

        #endregion

        #region Ticket File

        public static readonly string TicketFilePath = "/content/images/OnlineVisitRequestFile/main/";
        public static readonly string TicketFilePathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/OnlineVisitRequestFile/main/");

        #endregion

        #region Seller Personal Video  Attachment Files

        public static readonly string SellerPersonalVideoAttachmentFilesServerPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/SellerPersonalVideoAttachmentFiles/Files/");
        public static readonly string SellerPersonalVideoAttachmentFilesChunkServerPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/SellerPersonalVideoAttachmentFiles/Chunks/");

        public static readonly string SellerPersonalVideoAttachmentFilesPath = "/content/images/SellerPersonalVideoAttachmentFiles/Files/";

        public static readonly string SellerPersonalVideoAttachmentFilesImagePath = "/content/images/SellerPersonalVideoAttachmentFiles/main/";
        public static string SellerPersonalVideoAttachmentFilesImageServer => Environment.GetEnvironmentVariable("WINDOW_SELLER_VIDEO_IMAGE_PATH") ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/SellerPersonalVideoAttachmentFiles/main/");

        public static readonly string SellerPersonalVideoAttachmentFilesImagePathThumb = "/content/images/SellerPersonalVideoAttachmentFiles/thumb/";
        public static string SellerPersonalVideoAttachmentFilesImagePathThumbServer => Environment.GetEnvironmentVariable("WINDOW_SELLER_VIDEO_THUMB_PATH") ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/SellerPersonalVideoAttachmentFiles/thumb/");

        #endregion

        #region Products

        public static readonly string ProductsPath = "/content/images/Products/main/";
        public static readonly string ProductsPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Products/main/");

        public static readonly string ProductsPathThumb = "/content/images/Products/thumb/";
        public static readonly string ProductsPathThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/Products/thumb/");

        public static readonly string DefaultProductAvatar = "/content/images/no-image.png";

        #endregion

        #region Products Gallery

        public static readonly string ProductsGalleryPath = "/content/images/ProductsGallery/main/";
        public static readonly string ProductsGalleryPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/ProductsGallery/main/");

        public static readonly string ProductsGalleryPathThumb = "/content/images/ProductsGallery/thumb/";
        public static readonly string ProductsGalleryPathThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/ProductsGallery/thumb/");

        public static readonly string DefaultProductsGalleryAvatar = "/content/images/no-image.png";

        #endregion

        #region Cheque File

        public static readonly string OrderChequePath = "/content/images/OrderCheque/main/";
        public static readonly string OrderChequePathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/OrderCheque/main/");

        public static readonly string OrderChequePathThumb = "/content/images/OrderCheque/thumb/";
        public static readonly string OrderChequePathThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/OrderCheque/thumb/");

        #endregion

        #region Cheque Receipt

        public static readonly string ChequeReceiptPath = "/content/images/ChequeReceipt/main/";
        public static readonly string ChequeReceiptPathServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/ChequeReceipt/main/");

        public static readonly string ChequeReceiptPathThumb = "/content/images/ChequeReceipt/thumb/";
        public static readonly string ChequeReceiptPathThumbServer = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/content/images/ChequeReceipt/thumb/");

        #endregion
    }
}
