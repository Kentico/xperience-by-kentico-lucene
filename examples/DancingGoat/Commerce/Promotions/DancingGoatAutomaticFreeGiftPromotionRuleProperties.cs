using System.Collections.Generic;

using CMS.ContentEngine;

using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace DancingGoat.Commerce;

/// <summary>
/// Properties for DancingGoat automatic free gift promotion rule.
/// </summary>
public class DancingGoatAutomaticFreeGiftPromotionRuleProperties : DancingGoatFreeGiftPromotionRuleProperties
{
    /// <summary>
    /// Gets or sets the gift product.
    /// </summary>
    [ContentItemSelectorComponent(
        typeof(ProductPromotionSchemaFilter),
        Label = "{$dancinggoat.automaticfreegiftpromotionrule.freegift.label$}",
        MinimumItems = 1,
        MaximumItems = 1,
        AllowContentItemCreation = false,
        Order = 110)]
    [RequiredValidationRule]
    public IEnumerable<ContentItemReference> FreeGift { get; set; } = [];
}
