using System;
using System.Collections.Generic;

using CMS.ContentEngine;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.DigitalCommerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Properties for DancingGoat cart item promotion rule.
/// Extends base cart item promotion rule properties with the scope: the products that count toward the minimum
/// purchase requirement and can receive the discount.
/// </summary>
public class DancingGoatCartItemPromotionRuleProperties : CartItemPromotionRuleProperties
{
    /// <summary>
    /// Gets or sets how products eligible for the promotion are selected.
    /// </summary>
    [DropDownComponent(
        Label = "{$dancinggoat.cartitempromotionrule.scope.label$}",
        ExplanationText = "{$dancinggoat.cartitempromotionrule.scope.explanation$}",
        Options = $"{DancingGoatCartItemPromotionRuleUtils.SCOPE_ANY_PRODUCT};{{$dancinggoat.cartitempromotionrule.scope.options.anyproduct$}}\n{DancingGoatCartItemPromotionRuleUtils.SCOPE_CATEGORIES};{{$dancinggoat.cartitempromotionrule.scope.options.categories$}}\n{DancingGoatCartItemPromotionRuleUtils.SCOPE_PRODUCTS};{{$dancinggoat.cartitempromotionrule.scope.options.products$}}\n{DancingGoatCartItemPromotionRuleUtils.SCOPE_TAGS};{{$dancinggoat.cartitempromotionrule.scope.options.tags$}}",
        Order = 1)]
    [RequiredValidationRule]
    public string Scope { get; set; } = DancingGoatCartItemPromotionRuleUtils.SCOPE_ANY_PRODUCT;


    /// <summary>
    /// Gets or sets the product categories that the promotion applies to.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatCartItemPromotionRuleUtils.SCOPE_CATEGORIES"/>.
    /// </summary>
    [TagSelectorComponent(
        "ProductCategories",
        Label = "{$dancinggoat.cartitempromotionrule.productcategories.label$}",
        MinSelectedTagsCount = 1,
        Order = 2)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatCartItemPromotionRuleUtils.SCOPE_CATEGORIES, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<TagReference> ProductCategories { get; set; } = [];


    /// <summary>
    /// Gets or sets the products that the promotion applies to.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatCartItemPromotionRuleUtils.SCOPE_PRODUCTS"/>.
    /// </summary>
    [ContentItemSelectorComponent(
        typeof(ProductPromotionSchemaFilter),
        Label = "{$dancinggoat.cartitempromotionrule.products.label$}",
        MinimumItems = 1,
        AllowContentItemCreation = false,
        Order = 3)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatCartItemPromotionRuleUtils.SCOPE_PRODUCTS, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<ContentItemReference> Products { get; set; } = [];


    /// <summary>
    /// Gets or sets the product tags that the promotion applies to.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatCartItemPromotionRuleUtils.SCOPE_TAGS"/>.
    /// </summary>
    [TagSelectorComponent(
        "ProductTags",
        Label = "{$dancinggoat.cartitempromotionrule.producttags.label$}",
        MinSelectedTagsCount = 1,
        Order = 4)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatCartItemPromotionRuleUtils.SCOPE_TAGS, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<TagReference> ProductTags { get; set; } = [];
}
