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
    private Dictionary<MongoId, double> _originalPrices = null!;
    private Dictionary<string, string> _originalLocales = null!;
    private bool _colourConverterInstalled;
    private bool _liveFleaPricesInstalled;

    private int _itemsUpdated;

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
        SetColours(true);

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
        _originalPrices = cloner.Clone(templateTable.Prices)!;
        _originalLocales = cloner.Clone(localeService.GetLocaleDb())!;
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
    private void SetColours(bool firstRun = false)
    {
        var sw = Stopwatch.StartNew();
        var itemTable = templateTable.Items;
        var priceTable = templateTable.Prices;
        var handbookTable = templateTable.Handbook;
        
        var baseClasses = typeof(BaseClasses).GetFields(BindingFlags.Static | BindingFlags.Public)
            .Select(x => x.GetValue(null)).Cast<MongoId>().ToList();

        foreach (var (mongoId, templateItem) in itemTable)
        {
            if (itemHelper.IsOfBaseclasses(mongoId, _bannedBaseClasses))
            {
                continue;
            }
            if (templateItem.Parent.IsEmpty || baseClasses.Contains(mongoId))
            {
                continue;
            }
            if (!firstRun)
            {
                if (!_originalPrices.TryGetValue(mongoId, out var originalPrice) || !priceTable.TryGetValue(mongoId, out var newPrice))
                    continue;

                if ((int)originalPrice == (int)newPrice)
                    continue;
            }
            
            double price;
            var handBookPrice = handbookTable.Items.Find(x => x.Id == mongoId)?.Price ?? 1;
            
            if (priceTable.TryGetValue(mongoId, out var pricesPrice))
            {
                price = pricesPrice;
            }
            else
            {
                price = handbookTable.Items.Find(x => x.Id == mongoId)?.Price ?? 1;
            }
            
            foreach (var (key, _) in ragfairConfig.Dynamic.UnreasonableModPrices)
            {
                if (!itemHelper.IsOfBaseclass(mongoId, key)) continue;
                if (price > handBookPrice *
                    ragfairConfig.Dynamic.UnreasonableModPrices[key].HandbookPriceOverMultiplier)
                {
                    price = handBookPrice * ragfairConfig.Dynamic.UnreasonableModPrices[key].NewPriceHandbookMultiplier;
                }
            }

            var traderPriceInfo = GetHighestTraderPriceRouble(mongoId);

            if (traderPriceInfo is null)
            {
                continue;
            }

            var height = itemTable[mongoId].Properties.Height;
            var width = itemTable[mongoId].Properties.Width;

            if (height <= 0 || width <= 0)
            {
                continue;
            }
            
            var pricePerSlot = Math.Round(price / (height * width));
            var validFleaItem = ragfairServerHelper.IsItemValidRagfairItem(itemHelper.GetItem(mongoId));

            string newBackgroundColour;
            var oldBackgroundColour = itemTable[mongoId].Properties.BackgroundColor;
            double descriptionPrice = 0;
            
            var addDescription = false;
            var perSlotDescription = false;
            if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.WEAPON))
            {
                newBackgroundColour = GetWeaponColour(price, validFleaItem, oldBackgroundColour);
                descriptionPrice = price;
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.AMMO))
            {
                var penetrationValue = itemTable[mongoId].Properties.PenetrationPower;
                newBackgroundColour = GetAmmoColour(penetrationValue, validFleaItem, oldBackgroundColour);
                descriptionPrice = price;
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.KEY))
            {
                newBackgroundColour = GetKeyColour(price, validFleaItem, oldBackgroundColour);
                descriptionPrice = price;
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
                        newBackgroundColour = GetItemColour(pricePerSlot, validFleaItem, oldBackgroundColour);
                        FinalizeItemAndLocales(pricePerSlot, validFleaItem, mongoId, traderPriceInfo, true);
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
                descriptionPrice = price;
                addDescription = true;
            }
            else if (itemHelper.IsOfBaseclass(mongoId, BaseClasses.MONEY))
            {
                newBackgroundColour = "black";
            }
            else
            {
                newBackgroundColour = GetItemColour(pricePerSlot, validFleaItem, oldBackgroundColour);
                descriptionPrice = pricePerSlot;
                addDescription = true;
                perSlotDescription = true;
            }

            if (addDescription)
            {
                FinalizeItemAndLocales(descriptionPrice, validFleaItem, mongoId, traderPriceInfo, perSlotDescription);
            }
            
            _itemsUpdated++;
            
            if (string.IsNullOrEmpty(newBackgroundColour)) continue;
            itemTable[mongoId].Properties.BackgroundColor = newBackgroundColour;
        }

        var time = sw.ElapsedMilliseconds;
        sw.Stop();
        _originalPrices = cloner.Clone(templateTable.Prices)!;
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
                actualHandbookPrice = 0;
                foreach (var item in preset.Items)
                {
                    actualHandbookPrice += handbookHelper.GetTemplatePrice(item.Template);
                }
            }

            var priceTraderBuysItemsAt =
                Math.Round(randomUtil.GetPercentOfValue(traderBuyBackPricePercent, actualHandbookPrice));

            var details = new TraderPriceTableDetails
            {
                TraderName = traderDetails.Base.Nickname ?? "Unknown",
                TraderPrice = priceTraderBuysItemsAt
            };

            if (_highestTraderPriceItems.TryGetValue(itemId, out var value) && priceTraderBuysItemsAt > _highestTraderPriceItems[itemId].TraderPrice)
            {
                value.TraderName = traderDetails.Base.Nickname ?? "Unknown";
                value.TraderPrice = priceTraderBuysItemsAt;
            }
            else
            {
                _highestTraderPriceItems.TryAdd(itemId, details);
            }
        }
        return _highestTraderPriceItems.TryGetValue(itemId, out var highestTraderPriceItemDetails) ? highestTraderPriceItemDetails : null;
    }

    private void FinalizeItemAndLocales(double? price, bool availableOnFlea, MongoId itemId, TraderPriceTableDetails traderPrice, bool perSlotDescription = false)
    {
        
        if (!_originalLocales.TryGetValue($"{itemId} Description", out var originalDescription) &&
            !_originalLocales.TryGetValue($"{itemId} description", out originalDescription))
        {
            logger.Warning($"[Item Valuation] No locale description for {itemId} - Report to the author of that item ID...skipping..");
            return;
        }
        
        foreach (var (locale, entry) in localeTable.Global)
        {
            var priceType = perSlotDescription ? "Per Slot:" : "Total:";
            
            var fleaText = availableOnFlea
                ? "<color=#17751b>Not Flea Banned</color>"
                : "<color=#751717>Flea Banned</color>";
            
            var traderText = traderPrice is not null
                ? $"\nTotal: {ConvertToRoubles(traderPrice.TraderPrice)} @ {traderPrice.TraderName}"
                : "";
            
            var newDescription =
                modConfig.UseTraderPriceColours && traderPrice.TraderPrice > 0
                    ? $"{priceType} {ConvertToRoubles(price)} @ {traderPrice.TraderName}\n {fleaText} \n\n {originalDescription}"
                    : $"{priceType} {ConvertToRoubles(price)} @ Flea {traderText}\n {fleaText} \n\n {originalDescription}";

            entry.AddTransformer(transformer =>
            {
                transformer[$"{itemId} Description"] = newDescription;

                return transformer;
            });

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
    public double TraderPrice;
    public string TraderName = string.Empty;
}