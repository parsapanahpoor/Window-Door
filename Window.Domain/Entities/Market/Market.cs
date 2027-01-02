using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Window.Domain.Entities.Account;
using Window.Domain.Entities.Common;

namespace Window.Domain.Entities.Market
{
    public class Market : BaseEntity
    {
        #region properties

        public ulong UserId { get; set; }

        public string MarketName { get; set; }

        public MarketPersonalsInfoState MarketPersonalsInfoState { get; set; }

        public int ActivationTariff { get; set; }

        public Pricing.SellerPricingMode PricingMode { get; set; }
        public decimal GlobalMarkupPercentage { get; set; }
        public DateTime? PricingSelectedAtUtc { get; set; }
        public DateTime? PricingUpdatedAtUtc { get; set; }

        public int? FirstMonthTariff { get; set; }

        [System.ComponentModel.DataAnnotations.MaxLength(64)]
        public string? FirstMonthAuthority { get; set; }

        [System.ComponentModel.DataAnnotations.MaxLength(64)]
        public string? FirstMonthPaymentReference { get; set; }

        /// <summary>Set once when the new-seller notification was generated for this store.</summary>
        public DateTime? SellerRegistrationNotifiedAtUtc { get; set; }

        /// <summary>Identity of the current review request cycle; a new value starts a new cycle.</summary>
        public Guid? ReviewCycleId { get; set; }

        /// <summary>UTC time of the successful explicit review submission for the current cycle.</summary>
        public DateTime? ReviewSubmittedAtUtc { get; set; }

        #endregion

        #region relations

        public User User { get; set; }

        public MarketPersonalInfo MarketPersonalInfo { get; set; }

        public List<MarketLinks> MarketLinks { get; set; }

        public List<MarketWorkSamle> MarketWorkSamle { get; set; }

        public ICollection<MarketUsers> MarketUsers { get; set; }

        public ICollection<MarketChargeInfo> MarketChargeInfos { get; set; }

        #endregion
    }
}
