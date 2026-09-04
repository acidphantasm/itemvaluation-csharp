using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Linq;
using System.Reflection;

namespace ItemValuation.Client
{
    /// <summary>Append the recommendation to the existing item hover text.</summary>
    internal sealed class HoverPricePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(SimpleTooltip)).First(m => m.Name == "Show"
                && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(string));

        [PatchPrefix]
        private static void Prefix(ref string text)
        {
            try
            {
                var price = Valuation.Describe(ItemUiContext.Instance?.CurrentItemContext?.Item);
                if (!string.IsNullOrEmpty(price)) text += "<br>" + price;
            }
            catch (Exception ex) { Plugin.Warn("Item hover valuation failed: " + ex.Message); }
        }
    }

    /// <summary>Use the same instance-specific quote whenever EFT refreshes the item card.</summary>
    internal sealed class ItemCardPricePatch : ModulePatch
    {
        private static readonly FieldInfo ItemField = AccessTools.Field(typeof(ItemSpecificationPanel), "_item");
        private static readonly FieldInfo LabelsField = AccessTools.Field(typeof(ItemSpecificationPanel), "_itemLabels");

        // SPT 4.1.3: this method resets the description and refreshes installed-part controls.
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ItemSpecificationPanel), "method_1");

        [PatchPostfix]
        private static void Postfix(ItemSpecificationPanel __instance)
        {
            try
            {
                if (!__instance.Examined) return;
                var item = ItemField.GetValue(__instance) as Item;
                var labels = LabelsField.GetValue(__instance) as ItemInfoWindowLabels;
                var price = Valuation.Describe(item);
                if (labels?._description != null && !string.IsNullOrEmpty(price))
                    labels.SetDescriptionText(price + "<br><br>" + labels._description.text);
            }
            catch (Exception ex) { Plugin.Warn("Item card valuation failed: " + ex.Message); }
        }
    }
}
