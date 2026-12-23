namespace ItemValuation;

using System.Reflection;
using System.Text.Json;
using SPTarkov.Server.Core.DI;

public class ConfigProvider(ItemValuationModConfig config) : IOnDIConstruct
{
    private static readonly string ConfigPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? throw new InvalidOperationException(), "config.json");

    private readonly SemaphoreSlim _saveLock = new(1, 1);

    internal Func<ItemValuationModConfig, bool>? SettingsSaved { get; set; }

    public async Task<bool> SaveAsync(ItemValuationModConfig updatedConfig)
    {
        await _saveLock.WaitAsync();
        try
        {
            var temporaryPath = ConfigPath + ".tmp";
            try
            {
                await SaveConfigToDiskAsync(updatedConfig, temporaryPath, CancellationToken.None);
                File.Move(temporaryPath, ConfigPath, true);
                config.UseTraderPriceColours = updatedConfig.UseTraderPriceColours;
                config.ColourNormalItems = updatedConfig.ColourNormalItems;
                config.ColourFleaBannedItems = updatedConfig.ColourFleaBannedItems;
                config.ShowFleaStatusForItems = updatedConfig.ShowFleaStatusForItems;
                config.ShowFleaPriceForItems = updatedConfig.ShowFleaPriceForItems;
                config.BadItemPerSlotMaxValue = updatedConfig.BadItemPerSlotMaxValue;
                config.PoorItemPerSlotMaxValue = updatedConfig.PoorItemPerSlotMaxValue;
                config.FairItemPerSlotMaxValue = updatedConfig.FairItemPerSlotMaxValue;
                config.GoodItemPerSlotMaxValue = updatedConfig.GoodItemPerSlotMaxValue;
                config.VeryGoodItemPerSlotMaxValue = updatedConfig.VeryGoodItemPerSlotMaxValue;
                config.ColourKeys = updatedConfig.ColourKeys;
                config.ColourFleaBannedKeys = updatedConfig.ColourFleaBannedKeys;
                config.ShowFleaStatusForKeys = updatedConfig.ShowFleaStatusForKeys;
                config.ShowFleaPriceForKeys = updatedConfig.ShowFleaPriceForKeys;
                config.BadKeyMaxValue = updatedConfig.BadKeyMaxValue;
                config.PoorKeyMaxValue = updatedConfig.PoorKeyMaxValue;
                config.FairKeyMaxValue = updatedConfig.FairKeyMaxValue;
                config.GoodKeyMaxValue = updatedConfig.GoodKeyMaxValue;
                config.VeryGoodKeyMaxValue = updatedConfig.VeryGoodKeyMaxValue;
                config.DamageAndPenStatsInName = updatedConfig.DamageAndPenStatsInName;
                config.DamageAndPenStatsInShortNameWarningTiny = updatedConfig.DamageAndPenStatsInShortNameWarningTiny;
                config.AmmoShortNameSizePercent = updatedConfig.AmmoShortNameSizePercent;
                config.ColourAmmo = updatedConfig.ColourAmmo;
                config.ColourFleaBannedAmmo = updatedConfig.ColourFleaBannedAmmo;
                config.ShowFleaStatusForAmmo = updatedConfig.ShowFleaStatusForAmmo;
                config.ShowFleaPriceForAmmo = updatedConfig.ShowFleaPriceForAmmo;
                config.BadAmmoMaxPen = updatedConfig.BadAmmoMaxPen;
                config.PoorAmmoMaxPen = updatedConfig.PoorAmmoMaxPen;
                config.FairAmmoMaxPen = updatedConfig.FairAmmoMaxPen;
                config.GoodAmmoMaxPen = updatedConfig.GoodAmmoMaxPen;
                config.VeryGoodAmmoMaxPen = updatedConfig.VeryGoodAmmoMaxPen;
                config.ColourWeapons = updatedConfig.ColourWeapons;
                config.ColourFleaBannedWeapons = updatedConfig.ColourFleaBannedWeapons;
                config.ShowFleaStatusForWeapons = updatedConfig.ShowFleaStatusForWeapons;
                config.ShowFleaPriceForWeapons = updatedConfig.ShowFleaPriceForWeapons;
                config.BadWeaponMaxValue = updatedConfig.BadWeaponMaxValue;
                config.PoorWeaponMaxValue = updatedConfig.PoorWeaponMaxValue;
                config.FairWeaponMaxValue = updatedConfig.FairWeaponMaxValue;
                config.GoodWeaponMaxValue = updatedConfig.GoodWeaponMaxValue;
                config.VeryGoodWeaponMaxValue = updatedConfig.VeryGoodWeaponMaxValue;
                config.ColourArmours = updatedConfig.ColourArmours;
                config.ColourFleaBannedArmour = updatedConfig.ColourFleaBannedArmour;
                config.ShowFleaStatusForArmour = updatedConfig.ShowFleaStatusForArmour;
                config.ShowFleaPriceForArmour = updatedConfig.ShowFleaPriceForArmour;
                config.BadArmourMaxPlateClass = updatedConfig.BadArmourMaxPlateClass;
                config.PoorArmourMaxPlateClass = updatedConfig.PoorArmourMaxPlateClass;
                config.FairArmourMaxPlateClass = updatedConfig.FairArmourMaxPlateClass;
                config.GoodArmourMaxPlateClass = updatedConfig.GoodArmourMaxPlateClass;
                config.VeryGoodArmourMaxPlateClass = updatedConfig.VeryGoodArmourMaxPlateClass;
                config.BadColour = updatedConfig.BadColour;
                config.PoorColour = updatedConfig.PoorColour;
                config.FairColour = updatedConfig.FairColour;
                config.GoodColour = updatedConfig.GoodColour;
                config.VeryGoodColour = updatedConfig.VeryGoodColour;
                config.ExceptionalColour = updatedConfig.ExceptionalColour;
                config.FleaBannedColour = updatedConfig.FleaBannedColour;

                return SettingsSaved?.Invoke(updatedConfig) == true;
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public static async Task OnDIConstructAsync(IServiceCollection serviceCollection, CancellationToken ct)
    {
        ItemValuationModConfig config = await LoadConfigFromDiskAsync(ct);
        serviceCollection.AddSingleton(config);
        serviceCollection.AddSingleton<ConfigProvider>();
    }

    private static async Task<ItemValuationModConfig> LoadConfigFromDiskAsync(CancellationToken ct)
    {
        if (!File.Exists(ConfigPath))
        {
            var defaultConfig = new ItemValuationModConfig();
            await SaveConfigToDiskAsync(defaultConfig, ConfigPath, ct);
            return defaultConfig;
        }

        await using FileStream stream = File.OpenRead(ConfigPath);
        var config = await JsonSerializer.DeserializeAsync<ItemValuationModConfig>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);

        return config ?? new ItemValuationModConfig();
    }

    private static async Task SaveConfigToDiskAsync(ItemValuationModConfig config, string path, CancellationToken ct)
    {
        await using FileStream stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, config, new JsonSerializerOptions { WriteIndented = true }, ct);
    }
}
