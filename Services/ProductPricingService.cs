using EcommerceApp.Models;
using EcommerceApp.Helpers;

namespace EcommerceApp.Services
{
    public sealed record ProductPriceResult(
        bool IsValid,
        string? ErrorMessage,
        decimal UnitPrice,
        decimal? SelectedWeightKg,
        decimal? SelectedPricePerKg,
        bool CuttingSelected,
        decimal CuttingFeeApplied);

    public interface IProductPricingService
    {
        ProductPriceResult Calculate(Product product, decimal? selectedWeightKg = null, bool cuttingSelected = false);
    }

    public class ProductPricingService : IProductPricingService
    {
        public ProductPriceResult Calculate(Product product, decimal? selectedWeightKg = null, bool cuttingSelected = false)
        {
            if (!Enum.IsDefined(product.SellingMode))
                return Invalid("طريقة بيع المنتج غير صحيحة.");
            if (product.SellingMode != SellingMode.ByWeight)
            {
                if (product.Price <= 0 || !Money.HasSupportedPrecision(product.Price))
                    return Invalid("سعر المنتج غير صحيح.");
                return new ProductPriceResult(
                    true,
                    null,
                    product.Price,
                    null,
                    null,
                    false,
                    0m);
            }

            if (!selectedWeightKg.HasValue ||
                !product.MinKg.HasValue ||
                !product.MaxKg.HasValue ||
                !product.StepKg.HasValue ||
                product.MinKg <= 0 ||
                product.MaxKg <= product.MinKg ||
                product.StepKg <= 0)
            {
                return Invalid("إعدادات بيع المنتج بالوزن غير مكتملة.");
            }

            var weight = selectedWeightKg.Value;
            if (!Money.HasSupportedPrecision(weight))
                return Invalid("الوزن المحدد يقبل منزلتين عشريتين فقط.");
            if (weight < product.MinKg.Value || weight > product.MaxKg.Value)
            {
                return Invalid("الوزن المحدد خارج النطاق المسموح.");
            }

            var stepOffset = weight - product.MinKg.Value;
            if (stepOffset % product.StepKg.Value != 0)
            {
                return Invalid("الوزن المحدد لا يطابق مقدار الزيادة المسموح.");
            }

            var tier = product.WeightTiers
                .Where(t => weight >= t.FromKg && weight <= t.ToKg)
                .OrderByDescending(t => t.FromKg)
                .FirstOrDefault();

            var pricePerKg = tier?.PricePerKg ?? product.PricePerKg;
            if (pricePerKg <= 0)
            {
                return Invalid("سعر الكيلوجرام لهذا المنتج غير صالح.");
            }

            var applyCutting = cuttingSelected && product.AllowCutting;
            var cuttingFee = applyCutting ? product.CuttingFee : 0m;
            if (cuttingFee < 0)
            {
                return Invalid("رسوم التقطيع لا يمكن أن تكون سالبة.");
            }

            var unitPrice = Money.Round(checked((weight * pricePerKg) + cuttingFee));
            return new ProductPriceResult(
                true,
                null,
                unitPrice,
                weight,
                pricePerKg,
                applyCutting,
                cuttingFee);
        }

        private static ProductPriceResult Invalid(string message) =>
            new(false, message, 0m, null, null, false, 0m);
    }
}
