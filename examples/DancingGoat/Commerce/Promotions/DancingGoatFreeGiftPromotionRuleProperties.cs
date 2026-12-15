using System;
using System.Collections.Generic;

using CMS.ContentEngine;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.DigitalCommerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Properties shared by the DancingGoat free gift promotion rules.
/// Extends base free gift promotion rule properties with the scope: the products that count toward the minimum purchase requirement.
/// </summary>
public abstract class DancingGoatFreeGiftPromotionRuleProperties : FreeGiftPromotionRuleProperties
{
    /// <summary>
    /// Gets or sets the scope of the requirement (any product, categories, products, or tags).
    /// </summary>
    [DropDownComponent(
        Label = "{$dancinggoat.freegiftpromotionrule.scope.label$}",
        ExplanationText = "{$dancinggoat.freegiftpromotionrule.scope.explanation$}",
        Options = $"{DancingGoatFreeGiftPromotionRuleUtils.SCOPE_ANY_PRODUCT};{{$dancinggoat.freegiftpromotionrule.scope.options.anyproduct$}}\n{DancingGoatFreeGiftPromotionRuleUtils.SCOPE_CATEGORIES};{{$dancinggoat.freegiftpromotionrule.scope.options.categories$}}\n{DancingGoatFreeGiftPromotionRuleUtils.SCOPE_PRODUCTS};{{$dancinggoat.freegiftpromotionrule.scope.options.products$}}\n{DancingGoatFreeGiftPromotionRuleUtils.SCOPE_TAGS};{{$dancinggoat.freegiftpromotionrule.scope.options.tags$}}",
        Order = 1)]
    [RequiredValidationRule]
    public string Scope { get; set; } = DancingGoatFreeGiftPromotionRuleUtils.SCOPE_ANY_PRODUCT;


    /// <summary>
    /// Gets or sets the product categories that the requirement counts.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatFreeGiftPromotionRuleUtils.SCOPE_CATEGORIES"/>.
    /// </summary>
    [TagSelectorComponent(
        "ProductCategories",
        Label = "{$dancinggoat.freegiftpromotionrule.productcategories.label$}",
        MinSelectedTagsCount = 1,
        Order = 2)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatFreeGiftPromotionRuleUtils.SCOPE_CATEGORIES, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<TagReference> ProductCategories { get; set; } = [];


    /// <summary>
    /// Gets or sets the products that the requirement counts.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatFreeGiftPromotionRuleUtils.SCOPE_PRODUCTS"/>.
    /// </summary>
    [ContentItemSelectorComponent(
        typeof(ProductPromotionSchemaFilter),
        Label = "{$dancinggoat.freegiftpromotionrule.products.label$}",
        MinimumItems = 1,
        AllowContentItemCreation = false,
        Order = 3)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatFreeGiftPromotionRuleUtils.SCOPE_PRODUCTS, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<ContentItemReference> Products { get; set; } = [];


    /// <summary>
    /// Gets or sets the product tags that the requirement counts.
    /// Only used when <see cref="Scope"/> is set to <see cref="DancingGoatFreeGiftPromotionRuleUtils.SCOPE_TAGS"/>.
    /// </summary>
    [TagSelectorComponent(
        "ProductTags",
        Label = "{$dancinggoat.freegiftpromotionrule.producttags.label$}",
        MinSelectedTagsCount = 1,
        Order = 4)]
    [VisibleIfEqualTo(nameof(Scope), DancingGoatFreeGiftPromotionRuleUtils.SCOPE_TAGS, StringComparison.InvariantCultureIgnoreCase)]
    [RequiredValidationRule]
    public IEnumerable<TagReference> ProductTags { get; set; } = [];
}
