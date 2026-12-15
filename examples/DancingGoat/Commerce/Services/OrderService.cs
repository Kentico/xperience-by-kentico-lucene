using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;

using DancingGoat.Models;

namespace DancingGoat.Commerce;

/// <summary>
/// Service for managing orders.
/// </summary>
public sealed class OrderService
{
    private readonly IOrderCreationService<OrderData, DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult, AddressDto> orderCreationService;
    private readonly OrderNumberGenerator orderNumberGenerator;


    /// <summary>
    /// Initializes a new instance of the <see cref="OrderService"/> class.
    /// </summary>
    public OrderService(
        IOrderCreationService<OrderData, DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult, AddressDto> orderCreationService,
        OrderNumberGenerator orderNumberGenerator)
    {
        this.orderCreationService = orderCreationService;
        this.orderNumberGenerator = orderNumberGenerator;
    }


    /// <summary>
    /// Creates an order based on the provided shopping cart and customer information.
    /// </summary>
    /// <remarks>
    /// The shipping and payment methods must be validated against the methods offered to the customer before calling this method.
    /// The order creation rejects a method that does not exist or is disabled, but it accepts an order without them.
    /// </remarks>
    /// <returns>Returns order number of newly create order.</returns>
    public async Task<int> CreateOrder(ShoppingCartDataModel shoppingCartData, CustomerViewModel customer, CustomerAddressViewModel billingAddress, ShippingAddressViewModel shippingAddress,
        int memberId, string languageName, int paymentMethodId, int shippingMethodId, CancellationToken cancellationToken)
    {
        if (shippingMethodId <= 0 || paymentMethodId <= 0)
        {
            throw new InvalidOperationException("Shipping and payment methods are required.");
        }

        var orderData = new OrderData()
        {
            OrderItems = shoppingCartData.Items.Select(item => new OrderItem()
            {
                ProductIdentifier = item.ProductIdentifier,
                Quantity = item.Quantity
            }),
            BillingAddress = ConvertAddress(billingAddress, customer),
            ShippingAddress = !shippingAddress.IsSameAsBilling ? ConvertAddress(shippingAddress, customer) : null,
            BuyerIdentifier = BuyerIdentifier.FromMemberId(memberId),
            PaymentMethodId = paymentMethodId,
            ShippingMethodId = shippingMethodId,
            OrderNumber = await orderNumberGenerator.GenerateOrderNumber(cancellationToken),
            CouponCodes = shoppingCartData.CouponCodes,
            FreeGiftItems = [.. shoppingCartData.FreeGiftClaims.Select(freeGiftClaim => new OrderFreeGiftItem
            {
                PromotionID = freeGiftClaim.PromotionId,
                ProductIdentifier = freeGiftClaim.ProductIdentifier,
                Quantity = 1
            })],
            LanguageName = languageName
        };

        var orderId = await orderCreationService.CreateOrder(orderData, cancellationToken);

        return orderId;
    }


    private static AddressDto ConvertAddress(CustomerAddressViewModel customerAddress, CustomerViewModel customer)
    {
        int.TryParse(customerAddress.CountryId, out var countryId);
        int.TryParse(customerAddress.StateId, out var stateId);

        return new AddressDto()
        {
            FirstName = customer.FirstName,
            LastName = customer.LastName,
            Company = customer.Company,
            Email = customer.Email,
            Phone = customer.PhoneNumber,
            Line1 = customerAddress.Line1,
            Line2 = customerAddress.Line2,
            City = customerAddress.City,
            Zip = customerAddress.PostalCode,
            CountryID = countryId,
            StateID = stateId,
        };
    }
}
