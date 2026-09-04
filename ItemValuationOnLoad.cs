namespace ItemValuation;

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Ragfair;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using Path=System.IO.Path;



[Injectable(TypePriority = OnLoadOrder.PostLoad + 100)]
public class ItemValuationOnLoad(
    ISptLogger<ItemValuationOnLoad> logger,
    TemplateTable templateTable,
    TradersTable tradersTable,
    LocaleTable localeTable,
    LocaleService localeService,
    ItemHelper itemHelper,
    RagfairConfig ragfairConfig,
    PresetHelper presetHelper,
    RandomUtil randomUtil,
    HandbookHelper handbookHelper,
    RagfairServerHelper ragfairServerHelper,
    FileUtil fileUtil,
    IReadOnlyList<SptMod> installedMods,
    ICloner cloner,
    ItemValuationModConfig modConfig)
    : IOnLoad
{
    private Dictionary<string, string>? _originalLocales;
    private bool _colourConverterInstalled;
    private bool _liveFleaPricesInstalled;

    private int _itemsUpdated = 0;

    private readonly Dictionary<MongoId, TraderPriceTableDetails> _highestTraderPriceItems = new();
    
    private readonly List<MongoId> _bannedBaseClasses =
    [
        BaseClasses.LOOT_CONTAINER,
        BaseClasses.STASH,
        BaseClasses.POCKETS,
        BaseClasses.RANDOM_LOOT_CONTAINER,
        BaseClasses.BUILT_IN_INSERTS,
        BaseClasses.HIDEOUT_AREA_CONTAINER
    ];

    private readonly List<string> _validArmourSlots =
    [
        "helmet_top",
        "helmet_back",
        "helmet_ears",
        "helmet_eyes",
        "helmet_jaw",
        "front_plate",
        "back_plate",
        "soft_armor_front",
        "soft_armor_back",
        "soft_armor_left",
        "soft_armor_right",
        "collar",
        "groin",
        "groin_back",
        "shoulder_l",
        "shoulder_r"
    ];

    public Task OnLoadAsync(CancellationToken token)
    {
        _colourConverterInstalled = IsColourConverterInstalled();
        _liveFleaPricesInstalled = IsLiveFleaPricesInstalled();
        if (!_colourConverterInstalled) MakeAdjustmentsForColourConverterMissing();
        
        StoreOriginalTables();
        SetColours();

        if (!_liveFleaPricesInstalled) return Task.CompletedTask;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(60), token);
                    SetColours();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, token);

        return Task.CompletedTask;
    }
    
    private void StoreOriginalTables()
    {
        _originalLocales = cloner.Clone(localeService.GetLocaleDb());
    }

    private void MakeAdjustmentsForColourConverterMissing()
    {
        modConfig.BadColour = "grey";
        modConfig.PoorColour = "default";
        modConfig.FairColour = "green";
        modConfig.GoodColour = "blue";
        modConfig.VeryGoodColour = "violet";
        modConfig.ExceptionalColour = "yellow";
        modConfig.FleaBannedColour = "tracerRed";
        logger.Warning("[ItemValuation] ColorConverterAPI is not found. If you want custom colours, install ColorConverterAPI.");
    }
    // Re-evaluate every template when market prices refresh. A preset's value can change when a
    // component changes price even if the root template's own price has stayed the same.
    private void SetColours()
    {
        var sw = Stopwatch.StartNew();
        var itemTable = templateTable.Items;
        var priceTable = templateTable.Prices;
        var handbookTable = templateTable.Handbook;
        
        var baseClasses = typeof(BaseClasses).GetFields(BindingFlags.Static | BindingFlags.Public)
            .Select(x => x.GetValue(null)).Cast<MongoId>();

        foreach (var (mongoId, templateItem) in itemTable)
        {
            if (itemHelper.IsOfBaseclasses(mongoId, _bannedBaseClasses)) continue;
            if (templateItem.Parent.IsEmpty || baseClasses.Contains(mongoId)) continue;
            // Server-side colours describe the default preset, not a player's concrete item.
            // Instance-specific valuation is handled separately by the client integration.
            var preset = presetHelper.GetDefaultPreset(mongoId);
            var fleaPrice = GetFleaPrice(mongoId, preset?.Items, priceTable, handbookTable);
            var traderPriceInfo = GetHighestTraderPriceRouble(mongoId);
            var slotCount = GetSlotCount(templateItem, preset?.Items);
            var fleaPricePerSlot = Math.Round(fleaPrice / slotCount);
            var traderPrice = traderPriceInfo?.traderPrice ?? 0;
            var traderPricePerSlot = Math.Round(traderPrice / slotCount);
            // Apply the selected price source to both total-value and per-slot colour thresholds.
            // A missing trader quote must not prevent an otherwise valid item from being coloured.
            var colourPrice = modConfig.UseTraderPriceColours && traderPrice > 0 ? traderPrice : fleaPrice;
            var colourPricePerSlot = modConfig.UseTraderPriceColours && traderPrice > 0
                ? traderPricePerSlot
                : fleaPricePerSlot;
            var validFleaItem = ragfairServerHelper.IsItemValidRagfairItem(itemHelper.GetItem(mongoId));

            var newBackgroundColour = String.Empty;
            var oldBackgroundColour = itemTable[mongoId].Properties.BackgroundColor;
            var addDescription = false;
            if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.WEAPON))
            {
                newBackgroundColour = GetWeaponColour(colourPrice, validFleaItem, oldBackgroundColour);
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.AMMO))
            {
                var penetrationValue = itemTable[mongoId].Properties.PenetrationPower;
                newBackgroundColour = GetAmmoColour(penetrationValue, validFleaItem, oldBackgroundColour);
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.KEY))
            {
                newBackgroundColour = GetKeyColour(colourPrice, validFleaItem, oldBackgroundColour);
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclasses(mongoId, [BaseClasses.ARMORED_EQUIPMENT, BaseClasses.VEST]))
            {
                var armourClass = itemTable[mongoId].Properties?.ArmorClass ?? 0;
                if (armourClass == 0)
                {
                    var itemSlots = itemTable[mongoId].Properties?.Slots;
                    if (itemSlots == null || !itemSlots.Any(slot => _validArmourSlots.Contains(slot.Name.ToLowerInvariant())))
                    {
                        newBackgroundColour = GetItemColour(colourPricePerSlot, validFleaItem, oldBackgroundColour);
                        FinalizeItemAndLocales(fleaPrice, slotCount, validFleaItem, mongoId, traderPriceInfo);
                        itemTable[mongoId].Properties.BackgroundColor = newBackgroundColour;
                        _itemsUpdated++;
                        continue;
                    }

                    var compatiblePlateTplPool = (itemSlots?
                        .Where(slot => _validArmourSlots.Contains(slot.Name.ToLowerInvariant()))
                        .Select(slot => slot.Properties?.Filters?.FirstOrDefault(f => f.Plate.HasValue)?.Plate)
                        .Where(p => p.HasValue)
                        .Select(p => p.Value)
                        .ToList()) ?? new List<MongoId>();
                    
                    if (compatiblePlateTplPool.Count == 0)
                        continue;
                    
                    var platesFromDb = compatiblePlateTplPool
                        .Select(itemHelper.GetItem)
                        .Where(item => item.Key)
                        .Select(item => item.Value)
                        .ToList();
                    
                    var minMaxPlates = GetMinMaxArmorPlateClass(platesFromDb);
                    
                    newBackgroundColour = GetArmourColour(minMaxPlates.Max, validFleaItem, oldBackgroundColour);
                }
                else
                {
                    newBackgroundColour = GetArmourColour(armourClass, validFleaItem, oldBackgroundColour);
                }
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.MONEY))
            {
                newBackgroundColour = "black";
            }
            else
            {
                newBackgroundColour = GetItemColour(colourPricePerSlot, validFleaItem, oldBackgroundColour);
                addDescription = true;
            }

            if (addDescription)
            {
                FinalizeItemAndLocales(fleaPrice, slotCount, validFleaItem, mongoId, traderPriceInfo);
            }
            
            _itemsUpdated++;
            
            if (string.IsNullOrEmpty(newBackgroundColour)) continue;
            itemTable[mongoId].Properties.BackgroundColor = newBackgroundColour;
        }

        var time = sw.ElapsedMilliseconds;
        sw.Stop();
        Console.WriteLine($"[Item Valuation] Updated {_itemsUpdated} items in {time} ms");
        _itemsUpdated = 0;
    }

    private TraderPriceTableDetails? GetHighestTraderPriceRouble(MongoId itemId)
    {
        var preset = presetHelper.GetDefaultPreset(itemId);
        var traders = tradersTable;
        var actualHandbookPrice = handbookHelper.GetTemplatePrice(itemId);

        if (_highestTraderPriceItems.TryGetValue(itemId, out var highestPriceDetails)) return highestPriceDetails;
        
        foreach (var (traderId, traderDetails) in traders)
        {
            var traderBase = traderDetails.Base;
            if (traderBase.ItemsBuy is null) continue;
            if (!itemHelper.IsOfBaseclasses(itemId, traderBase.ItemsBuy.Category.ToList())) continue;
            
            var traderBuyBackPricePercent = 100 - traderBase.LoyaltyLevels[0].BuyPriceCoefficient;

            if (preset is not null)
            {
                actualHandbookPrice = GetPresetHandbookPrice(preset.Items);
            }

            var priceTraderBuysItemsAt =
                Math.Round(randomUtil.GetPercentOfValue(traderBuyBackPricePercent ?? 0, actualHandbookPrice));

            var details = new TraderPriceTableDetails
            {
                traderName = traderDetails.Base.Nickname ?? "Unknown",
                traderPrice = priceTraderBuysItemsAt
            };

            if (_highestTraderPriceItems.TryGetValue(itemId, out var value) && priceTraderBuysItemsAt > _highestTraderPriceItems[itemId].traderPrice)
            {
                value.traderName = traderDetails.Base.Nickname ?? "Unknown";
                value.traderPrice = priceTraderBuysItemsAt;
            }
            else
            {
                _highestTraderPriceItems.TryAdd(itemId, details);
            }
        }
        return _highestTraderPriceItems.TryGetValue(itemId, out var highestTraderPriceItemDetails) ? highestTraderPriceItemDetails : null;
    }

    /// <summary>
    /// Estimates a template's default-preset value by summing the root and its components.
    /// This is a colour-classification estimate, not the minimum of live flea offers.
    /// </summary>
    private double GetFleaPrice(
        MongoId itemId,
        IEnumerable<Item>? presetItems,
        Dictionary<MongoId, double> priceTable,
        HandbookBase handbookTable)
    {
        if (presetItems is null)
        {
            return GetAdjustedFleaPrice(itemId, priceTable, handbookTable);
        }

        var items = presetItems.ToList();
        return items.Select((item, index) =>
        {
            // Preset items are root-first: value one assembled root, but preserve child stack
            // quantities (for example cartridges). Missing child quantities default to one.
            var count = index == 0 ? 1 : Math.Max(1, item.Upd?.StackObjectsCount ?? 1);
            return GetAdjustedFleaPrice(item.Template, priceTable, handbookTable) * count;
        }).Sum();
    }

    /// <summary>
    /// Calculates the handbook basis of one default assembly, including child stack quantities,
    /// before applying the trader buyback coefficient.
    /// </summary>
    private double GetPresetHandbookPrice(IEnumerable<Item> presetItems)
    {
        return presetItems.Select((item, index) =>
        {
            var count = index == 0 ? 1 : Math.Max(1, item.Upd?.StackObjectsCount ?? 1);
            return handbookHelper.GetTemplatePrice(item.Template) * count;
        }).Sum();
    }

    /// <summary>
    /// Uses the dynamic template price with a handbook fallback and applies SPT's configured
    /// excessive-mod-price cap to each component before assembly values are added together.
    /// </summary>
    private double GetAdjustedFleaPrice(
        MongoId itemId,
        Dictionary<MongoId, double> priceTable,
        HandbookBase handbookTable)
    {
        var handbookPrice = handbookTable.Items.Find(x => x.Id == itemId)?.Price ?? 1;
        var price = priceTable.TryGetValue(itemId, out var dynamicPrice) ? dynamicPrice : handbookPrice;

        foreach (var (baseClass, limits) in ragfairConfig.Dynamic.UnreasonableModPrices)
        {
            if (!itemHelper.IsOfBaseclass(itemId, baseClass)) continue;
            if (price > handbookPrice * limits.HandbookPriceOverMultiplier)
            {
                return handbookPrice * limits.NewPriceHandbookMultiplier;
            }
        }

        return price;
    }

    /// <summary>
    /// Uses SPT's assembled-preset footprint when available; otherwise uses template dimensions.
    /// Clamping to one prevents missing or zero dimensions from causing division by zero.
    /// </summary>
    private int GetSlotCount(TemplateItem templateItem, ICollection<Item>? presetItems)
    {
        if (presetItems is not null && presetItems.Count > 0)
        {
            var presetRoot = presetItems.First();
            var presetSize = itemHelper.GetItemSize(presetItems, presetRoot.Id);
            return Math.Max(1, presetSize.Width * presetSize.Height);
        }

        return Math.Max(1, (templateItem.Properties.Width ?? 1) * (templateItem.Properties.Height ?? 1));
    }

    private void FinalizeItemAndLocales(
        double fleaPrice,
        int slotCount,
        bool availableOnFlea,
        MongoId itemId,
        TraderPriceTableDetails? traderPrice)
    {
        // A locale description belongs to an item TEMPLATE, so a price written here cannot know
        // the concrete item's FIR status, durability or installed weapon parts. The bundled client
        // renders the valuation from the actual Item instance in ItemSpecificationPanel.
        foreach (var (locale, entry) in localeTable.Global)
        {
            if (itemHelper.IsOfBaseclass(itemId, BaseClasses.AMMO) && modConfig.DamageAndPenStatsInName)
            {
                var ammoDetails = itemHelper.GetItem(itemId);
                if (ammoDetails.Key.Equals(true))
                {
                    var damage = ammoDetails.Value.Properties.Damage;
                    var penetration = ammoDetails.Value.Properties.PenetrationPower;
                    var originalName = _originalLocales[$"{itemId} Name"];
                    var newName = $"{originalName} <color=#808080>[{damage}/{penetration}]</color>";
                    
                    entry.AddTransformer(transformer =>
                    {
                        transformer[$"{itemId} Name"] = newName;

                        return transformer;
                    });

                    if (modConfig.DamageAndPenStatsInShortNameWarningTiny)
                    {
                        var originalShortName = _originalLocales[$"{itemId} ShortName"];
                        var newShortName = $"<sup><color=#808080>[{damage}/{penetration}]</color></sup> {originalShortName}";
                        
                        
                        entry.AddTransformer(transformer =>
                        {
                            transformer[$"{itemId} ShortName"] = newShortName;

                            return transformer;
                        });
                    }
                }
            }
        }
    }

    private string ConvertToRoubles(double? price)
    {
        NumberFormatInfo customFormat = new NumberFormatInfo();
        customFormat.CurrencySymbol = "₽";
        customFormat.CurrencyDecimalSeparator = ".";
        customFormat.CurrencyGroupSeparator = ",";
        customFormat.CurrencyDecimalDigits = 0;

        double nonNullable = price ?? 0;
        return nonNullable.ToString("C" , customFormat);
    }

    private string GetItemColour(double? pricePerSlot, bool availableOnFlea, string? oldBackgroundColour)
    {
        if (modConfig.ColourFleaBannedItems && !availableOnFlea) return modConfig.FleaBannedColour;
        if (!modConfig.ColourNormalItems) return oldBackgroundColour;
        if (pricePerSlot < modConfig.BadItemPerSlotMaxValue) return modConfig.BadColour;
        if (pricePerSlot < modConfig.PoorItemPerSlotMaxValue) return modConfig.PoorColour;
        if (pricePerSlot < modConfig.FairItemPerSlotMaxValue) return modConfig.FairColour;
        if (pricePerSlot < modConfig.GoodItemPerSlotMaxValue) return modConfig.GoodColour;
        if (pricePerSlot < modConfig.VeryGoodItemPerSlotMaxValue) return modConfig.VeryGoodColour;
        return modConfig.ExceptionalColour;
    }

    private string GetKeyColour(double pricePerSlot, bool availableOnFlea, string? oldBackgroundColour)
    {
        if (modConfig.ColourFleaBannedKeys && !availableOnFlea) return modConfig.FleaBannedColour;
        if (!modConfig.ColourKeys) return oldBackgroundColour;
        if (pricePerSlot < modConfig.BadKeyMaxValue) return modConfig.BadColour;
        if (pricePerSlot < modConfig.PoorKeyMaxValue) return modConfig.PoorColour;
        if (pricePerSlot < modConfig.FairKeyMaxValue) return modConfig.FairColour;
        if (pricePerSlot < modConfig.GoodKeyMaxValue) return modConfig.GoodColour;
        if (pricePerSlot < modConfig.VeryGoodKeyMaxValue) return modConfig.VeryGoodColour;
        return modConfig.ExceptionalColour;
    }

    private string GetArmourColour(int armourClass, bool availableOnFlea, string? oldBackgroundColour)
    {
        if (modConfig.ColourFleaBannedArmour && !availableOnFlea) return modConfig.FleaBannedColour;
        if (!modConfig.ColourArmours) return oldBackgroundColour;
        if (armourClass <= modConfig.BadArmourMaxPlateClass) return modConfig.BadColour;
        if (armourClass <= modConfig.PoorArmourMaxPlateClass) return modConfig.PoorColour;
        if (armourClass <= modConfig.FairArmourMaxPlateClass) return modConfig.FairColour;
        if (armourClass <= modConfig.GoodArmourMaxPlateClass) return modConfig.GoodColour;
        if (armourClass <= modConfig.VeryGoodArmourMaxPlateClass) return modConfig.VeryGoodColour;
        return modConfig.ExceptionalColour;
    }

    private string GetWeaponColour(double price, bool availableOnFlea, string? oldBackgroundColour)
    {
        if (modConfig.ColourFleaBannedWeapons && !availableOnFlea) return modConfig.FleaBannedColour;
        if (!modConfig.ColourWeapons) return oldBackgroundColour;
        if (price < modConfig.BadWeaponMaxValue) return modConfig.BadColour;
        if (price < modConfig.PoorWeaponMaxValue) return modConfig.PoorColour;
        if (price < modConfig.FairWeaponMaxValue) return modConfig.FairColour;
        if (price < modConfig.GoodWeaponMaxValue) return modConfig.GoodColour;
        if (price < modConfig.VeryGoodWeaponMaxValue) return modConfig.VeryGoodColour;
        return modConfig.ExceptionalColour;
    }

    private string GetAmmoColour(int? penetration, bool availableOnFlea, string? oldBackgroundColour)
    {
        if (modConfig.ColourFleaBannedAmmo && !availableOnFlea) return modConfig.FleaBannedColour;
        if (!modConfig.ColourAmmo) return oldBackgroundColour;
        if (penetration <= modConfig.BadAmmoMaxPen) return modConfig.BadColour;
        if (penetration <= modConfig.PoorAmmoMaxPen) return modConfig.PoorColour;
        if (penetration <= modConfig.FairAmmoMaxPen) return modConfig.FairColour;
        if (penetration <= modConfig.GoodAmmoMaxPen) return modConfig.GoodColour;
        if (penetration <= modConfig.VeryGoodAmmoMaxPen) return modConfig.VeryGoodColour;
        return modConfig.ExceptionalColour;
    }
    
    private MinMax<int> GetMinMaxArmorPlateClass(IEnumerable<TemplateItem> platePool)
    {
        var armorClasses = platePool
            .Select(p => p.Properties.ArmorClass)
            .Where(ac => ac.HasValue)
            .Select(ac => ac.Value)
            .ToList();

        if (!armorClasses.Any())
            return new MinMax<int> { Min = 0, Max = 0 };

        return new MinMax<int>
        {
            Min = armorClasses.Min(),
            Max = armorClasses.Max()
        };
    }

    private bool IsColourConverterInstalled()
    {
        var pluginName = "RaiRai.ColorConverterAPI.dll";
        try
        {
            var currentDirectory = Directory.GetCurrentDirectory();
            var currentDirInfo = new DirectoryInfo(currentDirectory);
            var parentDirectoryInfo = currentDirInfo.Parent;
            if (parentDirectoryInfo != null)
            {
                var pluginPath = Path.Combine(parentDirectoryInfo.FullName, "BepInEx", "plugins", pluginName);
            
                if (fileUtil.FileExists(pluginPath)) return true;
            }

            return false;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            throw;
        }
    }

    private bool IsLiveFleaPricesInstalled()
    {
        return installedMods.Any(x => x.ModMetadata.ModGuid == "xyz.drakia.livefleaprices");
    }
}
public class TraderPriceTableDetails
{
    public double traderPrice;
    // Keep the display name usable when a modded trader does not provide a nickname.
    public string traderName = "Unknown";
}
