using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Websites.Routing;

namespace DancingGoat.Commerce;

/// <summary>
/// Repository for promotions the storefront can offer to the customer.
/// </summary>
public sealed class PromotionRepository : CachedRepositoryBase
{
    private readonly IInfoProvider<PromotionInfo> promotionInfoProvider;
    private readonly IInfoProvider<PromotionCouponInfo> promotionCouponInfoProvider;


    /// <summary>
    /// Initializes a new instance of the <see cref="PromotionRepository"/> class.
    /// </summary>
    /// <param name="websiteChannelContext">The website channel context.</param>
    /// <param name="cache">The cache.</param>
    /// <param name="cacheDependencyBuilderFactory">The cache dependency builder factory.</param>
    /// <param name="promotionInfoProvider">The promotion info provider.</param>
    /// <param name="promotionCouponInfoProvider">The promotion coupon info provider.</param>
    public PromotionRepository(IWebsiteChannelContext websiteChannelContext, IProgressiveCache cache, ICacheDependencyBuilderFactory cacheDependencyBuilderFactory,
                               IInfoProvider<PromotionInfo> promotionInfoProvider, IInfoProvider<PromotionCouponInfo> promotionCouponInfoProvider)
        : base(websiteChannelContext, cache, cacheDependencyBuilderFactory)
    {
        this.promotionInfoProvider = promotionInfoProvider;
        this.promotionCouponInfoProvider = promotionCouponInfoProvider;
    }


    /// <summary>
    /// Retrieves the active promotions of the given type that the customer can use now.
    /// </summary>
    /// <param name="promotionType">Type of the promotions to retrieve.</param>
    /// <param name="appliedCouponCodes">Coupon codes applied in the shopping cart. A coupon-activated promotion is included only when its code is applied.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// Promotions within their active date range that have no coupon, or whose coupon code is in <paramref name="appliedCouponCodes"/>.
    /// </returns>
    public async Task<IEnumerable<PromotionInfo>> GetActivePromotions(PromotionType promotionType, IEnumerable<string> appliedCouponCodes, CancellationToken cancellationToken)
    {
        var appliedCodes = new HashSet<string>(appliedCouponCodes ?? [], StringComparer.OrdinalIgnoreCase);

        var promotions = await GetCurrentlyActivePromotions(cancellationToken);
        var coupons = await GetCoupons(cancellationToken);

        var activatingCodesByPromotionId = coupons.ToLookup(coupon => coupon.PromotionCouponPromotionID, coupon => coupon.PromotionCouponCode);

        return promotions
            .Where(promotion => promotion.PromotionType == promotionType)
            .Where(promotion =>
            {
                var activatingCodes = activatingCodesByPromotionId[promotion.PromotionID];

                return !activatingCodes.Any() || activatingCodes.Any(appliedCodes.Contains);
            })
            .ToList();
    }


    /// <summary>
    /// Gets the available promotions based on the specified criteria.
    /// </summary>
    /// <param name="promotionType">Type of the promotion to filter by.</param>
    /// <param name="promotionRuleIdentifier">Identifier of the promotion rule to filter by.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the operation.</param>
    /// <returns>A collection of available promotions matching the specified criteria.</returns>
    public async Task<IEnumerable<PromotionInfo>> GetAvailablePromotions(PromotionType promotionType, string promotionRuleIdentifier, CancellationToken cancellationToken)
    {
        var promotions = (await GetCurrentlyActivePromotions(cancellationToken))
            .Where(promotion => promotion.PromotionType == promotionType);

        if (promotionRuleIdentifier != null)
        {
            promotions = promotions.Where(promotion => string.Equals(promotion.PromotionRuleIdentifier, promotionRuleIdentifier, StringComparison.InvariantCultureIgnoreCase));
        }

        return promotions.ToList();
    }


    /// <summary>
    /// Retrieves the coupon code that activates each of the promotions.
    /// </summary>
    /// <param name="promotionIds">Identifiers of the promotions to examine.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the operation.</param>
    /// <returns>
    /// Promotion identifier to coupon code. A promotion that needs no coupon code is not in the result. When
    /// several coupon codes activate the promotion, the oldest one is taken, so that the product detail keeps
    /// naming the same code.
    /// </returns>
    public async Task<IDictionary<int, string>> GetActivatingCouponCodes(IEnumerable<int> promotionIds, CancellationToken cancellationToken)
    {
        var promotionIdSet = promotionIds.ToHashSet();
        var coupons = await GetCoupons(cancellationToken);

        return coupons
            .Where(coupon => promotionIdSet.Contains(coupon.PromotionCouponPromotionID))
            .GroupBy(coupon => coupon.PromotionCouponPromotionID)
            .ToDictionary(promotionCoupons => promotionCoupons.Key, promotionCoupons => promotionCoupons.First().PromotionCouponCode);
    }


    /// <summary>
    /// Checks if the coupon code belongs to a promotion that is currently active.
    /// </summary>
    /// <param name="couponCode">The coupon code to check.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True if a coupon with the code exists and its promotion is active, false otherwise.</returns>
    /// <remarks>
    /// A coupon of an inactive promotion is treated as non-existent, so the storefront rejects it the same way as
    /// an unknown code.
    /// </remarks>
    public async Task<bool> CouponCodeHasActivePromotion(string couponCode, CancellationToken cancellationToken)
    {
        var activePromotionIds = (await GetCurrentlyActivePromotions(cancellationToken))
            .Select(promotion => promotion.PromotionID)
            .ToHashSet();
        var coupons = await GetCoupons(cancellationToken);

        return coupons.Any(coupon =>
            activePromotionIds.Contains(coupon.PromotionCouponPromotionID)
            && string.Equals(coupon.PromotionCouponCode, couponCode, StringComparison.OrdinalIgnoreCase));
    }


    /// <summary>
    /// Gets the display name of the promotion identified by <paramref name="promotionId"/>.
    /// </summary>
    /// <param name="promotionId">Identifier of the promotion.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The promotion display name, or <c>null</c> when no promotion is given, it cannot be found or it is not active.
    /// </returns>
    /// <example>
    /// Example return value: "Order over $200 - 5% off"
    /// </example>
    public async Task<string> GetPromotionDisplayName(int? promotionId, CancellationToken cancellationToken)
    {
        if (promotionId is null or 0)
        {
            return null;
        }

        var promotion = (await GetCurrentlyActivePromotions(cancellationToken))
            .FirstOrDefault(activePromotion => activePromotion.PromotionID == promotionId.Value);

        return string.IsNullOrEmpty(promotion?.PromotionDisplayName) ? null : promotion.PromotionDisplayName;
    }


    /// <summary>
    /// Gets the display names of multiple active promotions.
    /// </summary>
    /// <param name="promotionIds">Identifiers of the promotions.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A dictionary of promotion identifier to display name. A promotion that cannot be found or is not active
    /// is not in the result.
    /// </returns>
    public async Task<IReadOnlyDictionary<int, string>> GetPromotionDisplayNames(IEnumerable<int> promotionIds, CancellationToken cancellationToken)
    {
        var promotionIdSet = promotionIds.ToHashSet();
        if (promotionIdSet.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var promotions = await GetCurrentlyActivePromotions(cancellationToken);

        return promotions
            .Where(promotion => promotionIdSet.Contains(promotion.PromotionID))
            .ToDictionary(promotion => promotion.PromotionID, promotion => promotion.PromotionDisplayName);
    }


    /// <summary>
    /// Gets the promotions of all types that are within their active date range.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task<IEnumerable<PromotionInfo>> GetCurrentlyActivePromotions(CancellationToken cancellationToken)
    {
        var promotions = await GetCached(GetActiveOrScheduledPromotionsInternal, [nameof(PromotionRepository), nameof(GetActiveOrScheduledPromotionsInternal)], cancellationToken);
        var now = DateTime.Now;

        return promotions.Where(promotion => IsActive(promotion, now));
    }


    /// <summary>
    /// Gets the coupons of all promotions, ordered from the oldest one.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    private Task<IEnumerable<PromotionCouponInfo>> GetCoupons(CancellationToken cancellationToken)
    {
        return GetCached(GetCouponsInternal, [nameof(PromotionRepository), nameof(GetCouponsInternal)], cancellationToken);
    }


    private async Task<IEnumerable<PromotionInfo>> GetActiveOrScheduledPromotionsInternal(CancellationToken cancellationToken)
    {
        return await promotionInfoProvider.Get()
            .WhereNotNull(nameof(PromotionInfo.PromotionActiveFromWhen))
            .Where(new WhereCondition()
                .WhereNull(nameof(PromotionInfo.PromotionActiveToWhen))
                .Or()
                .WhereGreaterThan(nameof(PromotionInfo.PromotionActiveToWhen), DateTime.Now)
            )
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
    }


    private async Task<IEnumerable<PromotionCouponInfo>> GetCouponsInternal(CancellationToken cancellationToken)
    {
        return await promotionCouponInfoProvider.Get()
            .Columns(nameof(PromotionCouponInfo.PromotionCouponID), nameof(PromotionCouponInfo.PromotionCouponPromotionID), nameof(PromotionCouponInfo.PromotionCouponCode))
            .OrderBy(nameof(PromotionCouponInfo.PromotionCouponID))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
    }


    /// <summary>
    /// Evaluates whether the promotion is within its active date range at <paramref name="currentTime"/>.
    /// </summary>
    /// <remarks>
    /// A deactivated promotion has no activation date, a scheduled one activates in the future and an expired one
    /// ended in the past. None of them is active.
    /// </remarks>
    private static bool IsActive(PromotionInfo promotion, DateTime currentTime)
    {
        return promotion.PromotionActiveFromWhen < currentTime
            && (promotion.PromotionActiveToWhen is null || promotion.PromotionActiveToWhen > currentTime);
    }
}
