using System.Collections.Generic;

using CMS.ContentEngine;

using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace DancingGoat.Commerce;

/// <summary>
/// Properties for DancingGoat free gift promotion rule with the gift chosen by the customer.
/// </summary>
public class DancingGoatChosenFreeGiftPromotionRuleProperties : DancingGoatFreeGiftPromotionRuleProperties
{
    /// <summary>
    /// Gets or sets the products the customer chooses the gift from.
    /// </summary>
    [ContentItemSelectorComponent(
        typeof(ProductPromotionSchemaFilter),
        Label = "{$dancinggoat.chosenfreegiftpromotionrule.freegifts.label$}",
        MinimumItems = 1,
        AllowContentItemCreation = false,
        Order = 110)]
    [RequiredValidationRule]
    public IEnumerable<ContentItemReference> FreeGifts { get; set; } = [];
}
