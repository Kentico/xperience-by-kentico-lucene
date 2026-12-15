namespace DancingGoat.Models
{
    /// <summary>
    /// A free gift promotion the product detail advertises.
    /// </summary>
    /// <param name="Message">
    /// Text telling the customer what to buy to get the gift, naming the gift or the gifts to choose from. It names the
    /// coupon code to use and the need to sign in when the promotion requires them.
    /// </param>
    /// <param name="PromotionName">Name of a coupon-activated promotion, <c>null</c> for a promotion without a coupon.</param>
    /// <param name="PromotionDescription">Description of a coupon-activated promotion, <c>null</c> for a promotion without a coupon.</param>
    public record ProductFreeGiftPromotionViewModel(string Message, string PromotionName = null, string PromotionDescription = null);
}
