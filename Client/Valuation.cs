using Comfort.Common;
using EFT;
using EFT.HandBook;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI.Ragfair;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ItemValuation.Client
{
    /// <summary>Shared, read-only instance valuation for the hover tooltip and item card.</summary>
    internal static class Valuation
    {
        private static Dictionary<string, double> _prices = new();
        private static Trader[] _traders = Array.Empty<Trader>();
        private static readonly Dictionary<string, (string Name, double Price)> TraderQuotes = new();

        /// <summary>Replace, rather than merge, snapshots so disappeared offers cannot survive.</summary>
        internal static void LoadPrices(Dictionary<string, double> prices)
        {
            _prices = prices ?? new Dictionary<string, double>();
            TraderQuotes.Clear();
        }

        internal static void ResetTraders()
        {
            _traders = Array.Empty<Trader>();
            TraderQuotes.Clear();
        }

        /// <summary>Load assortments outside raids and follow replaced trader objects after raids.</summary>
        internal static void PrepareTraders(IEftSession session)
        {
            if (session?.Traders == null || Plugin.InRaid) return;
            var current = session.Traders.Where(t => !t.Settings.AvailableInRaid
                && t.Id != "638f541a29ffd1183d187f57").ToArray();
            if (current.Length == _traders.Length &&
                current.Zip(_traders, (a, b) => ReferenceEquals(a, b)).All(x => x)) return;
            _traders = current;
            TraderQuotes.Clear();
            foreach (var trader in current)
            {
                try { trader.RefreshAssortment(false, true); }
                catch (Exception ex) { Plugin.Warn("Trader assortment load failed: " + ex.Message); }
            }
        }

        /// <summary>
        /// Select the highest net payout; on a tie prefer the immediate trader payout.
        /// A missing component offer means that a complete flea quote is unavailable.
        /// </summary>
        internal static string Describe(Item item)
        {
            var session = Plugin.Session;
            if (item == null || session == null) return null;
            PrepareTraders(session);
            var quote = BestTrader(item);
            var label = quote.Name;
            var total = quote.Price;

            if (CanUseFlea(item, session) && TryFleaUnitPrice(item, out var unitPrice))
            {
                var count = Math.Max(1, item.StackObjectsCount);
                var listingPrice = Math.Ceiling(unitPrice);
                // Use the same tax calculator and per-unit listing convention as EFT's offer UI.
                var fee = Math.Ceiling(PriceCalculator.CalculateTaxPrice(
                    item, count, listingPrice, false));
                var net = Math.Max(0d, listingPrice * count - fee);
                if (double.IsFinite(net) && fee >= 0 &&
                    (Plugin.InRaid || CanPayFee(fee)) && net > total)
                {
                    label = "Flea market (minimum, after fee)";
                    total = net;
                }
            }
            if (label == null || total <= 0) return null;
            var size = item.CalculateCellSize();
            var slots = Math.Max(1, size.X * size.Y);
            var text = $"<b>{label}: {Format(total)}</b>";
            // A one-cell item already displays its per-slot value as the total.
            return slots > 1 ? text + $" ({Format(total / slots)} per slot)" : text;
        }

        /// <summary>Use real trader buyout quotes, which already include the entire item tree.</summary>
        private static (string Name, double Price) BestTrader(Item item)
        {
            var key = StateKey(item);
            if (TraderQuotes.TryGetValue(key, out var cached)) return cached;
            (string Name, double Price) result = (null, 0);
            foreach (var trader in _traders)
            {
                var quote = trader.GetUserItemPrice(item);
                if (quote == null) continue;
                var price = (double)quote.Value.Amount;
                // Trader quotes are in the trader's payout currency; comparisons use RUB.
                var currency = CurrencyUtil.GetCurrencyId(trader.Settings.Currency);
                if (!trader.CurrencyCourses.TryGetValue(currency, out var rate) || rate <= 0) continue;
                price *= rate;
                if (price > result.Price)
                    result = ("Best trader (" + trader.LocalizedName + ")", price);
            }
            // Never persist partial results while assortments are still loading.
            if (_traders.Length > 0 && !_traders.Any(t => t.AssortmentLoading))
            {
                if (TraderQuotes.Count >= 4000) TraderQuotes.Clear();
                TraderQuotes[key] = result;
            }
            return result;
        }

        /// <summary>Sum the actual receiver, installed mods, magazines and child ammunition stacks.</summary>
        private static bool TryFleaUnitPrice(Item root, out double total)
        {
            total = 0;
            foreach (var part in root.GetAllItems())
            {
                if (!_prices.TryGetValue(part.TemplateId.ToString(), out var price) ||
                    !double.IsFinite(price) || price <= 0) return false;
                var count = ReferenceEquals(part, root) ? 1 : Math.Max(1, part.StackObjectsCount);
                total += price * ConditionFactor(part) * count;
            }
            return total > 0;
        }

        /// <summary>Preserve EFT's condition/resource adjustment without inflating template prices.</summary>
        private static double ConditionFactor(Item item)
        {
            var handbook = Singleton<Handbook>.Instance;
            if (handbook == null) return 1;
            var count = Math.Max(1, item.StackObjectsCount);
            var full = handbook.GetBasePrice(item.TemplateId) * (double)count;
            if (full <= 0) return 1;
            var current = PriceCalculator.CalculateBasePriceForSingleItem(item, count, handbook);
            return Math.Max(0, Math.Min(1, current / full));
        }

        /// <summary>
        /// Menu checks use EFT's final item-selection rules. Raid checks estimate eligibility
        /// after successful extraction, not the ability to list an item while still in a raid.
        /// </summary>
        private static bool CanUseFlea(Item item, IEftSession session)
        {
            if (session.RagFair == null || !session.RagFair.Available) return false;
            if (Plugin.InRaid)
                return item.CanSellOnRagfair && !item.IsNotEmpty() &&
                    (!RagFair.Settings.isOnlyFoundInRaidAllowed || item.CanSellOnRagfairRaidRelated);
            var inventory = Plugin.Inventory;
            return inventory != null &&
                RagFair.CanBeSelectedAtRagfair(item, inventory, out _) &&
                session.RagFair.MyOffersCount < session.RagFair.GetMaxOffersCount(session.RagFair.MyRating);
        }

        /// <summary>Compare the listing fee against the same stash RUB pool used by EFT.</summary>
        private static bool CanPayFee(double fee)
        {
            if (fee == 0) return true;
            var inventory = Plugin.Inventory;
            if (inventory == null) return false;
            var money = InventoryExtension.GetMoneySums(inventory.Inventory.Stash.Grid.ContainedItems.Keys);
            return money.TryGetValue(ECurrencyType.RUB, out var roubles) && roubles >= fee;
        }

        /// <summary>Invalidate item quotes on assembly, ammo, condition, FIR or footprint changes.</summary>
        private static string StateKey(Item item)
        {
            var key = new StringBuilder();
            foreach (var part in item.GetAllItems())
                key.Append(part.Id).Append(':').Append(part.TemplateId).Append(':')
                    .Append(part.StackObjectsCount).Append(':').Append(part.SpawnedInSession)
                    .Append(':').Append(ConditionFactor(part).ToString("R", CultureInfo.InvariantCulture))
                    .Append(';');
            var size = item.CalculateCellSize();
            return key.Append(size.X).Append('x').Append(size.Y).ToString();
        }

        /// <summary>English, compact RUB amounts keep narrow tooltip text readable.</summary>
        private static string Format(double value)
        {
            value = Math.Round(value);
            if (value >= 1000000) return "RUB " + (value / 1000000).ToString("0.##", CultureInfo.InvariantCulture) + "M";
            if (value >= 10000) return "RUB " + (value / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k";
            return "RUB " + value.ToString("#,0", CultureInfo.InvariantCulture);
        }
    }
}
