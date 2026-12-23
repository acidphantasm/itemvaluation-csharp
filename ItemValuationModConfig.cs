namespace ItemValuation;

public class ItemValuationModConfig
{
    public bool UseTraderPriceColours { get; set; } = false;

    public bool ColourNormalItems { get; set; } = true;
    public bool ColourFleaBannedItems { get; set; } = true;
    public bool ShowFleaStatusForItems { get; set; } = true;
    public bool ShowFleaPriceForItems { get; set; } = true;
    public double BadItemPerSlotMaxValue { get; set; } = 5000;
    public double PoorItemPerSlotMaxValue { get; set; } = 10000;
    public double FairItemPerSlotMaxValue { get; set; } = 15000;
    public double GoodItemPerSlotMaxValue { get; set; } = 25000;
    public double VeryGoodItemPerSlotMaxValue { get; set; } = 35000;

    public bool ColourKeys { get; set; } = true;
    public bool ColourFleaBannedKeys { get; set; } = true;
    public bool ShowFleaStatusForKeys { get; set; } = true;
    public bool ShowFleaPriceForKeys { get; set; } = true;
    public double BadKeyMaxValue { get; set; } = 10000;
    public double PoorKeyMaxValue { get; set; } = 20000;
    public double FairKeyMaxValue { get; set; } = 30000;
    public double GoodKeyMaxValue { get; set; } = 50000;
    public double VeryGoodKeyMaxValue { get; set; } = 75000;

    public bool DamageAndPenStatsInName { get; set; } = true;
    public bool DamageAndPenStatsInShortNameWarningTiny { get; set; } = false;
    public int AmmoShortNameSizePercent { get; set; } = 65;
    public bool ColourAmmo { get; set; } = true;
    public bool ColourFleaBannedAmmo { get; set; } = false;
    public bool ShowFleaStatusForAmmo { get; set; } = true;
    public bool ShowFleaPriceForAmmo { get; set; } = true;
    public double BadAmmoMaxPen { get; set; } = 15;
    public double PoorAmmoMaxPen { get; set; } = 26;
    public double FairAmmoMaxPen { get; set; } = 35;
    public double GoodAmmoMaxPen { get; set; } = 44;
    public double VeryGoodAmmoMaxPen { get; set; } = 54;

    public bool ColourWeapons { get; set; } = true;
    public bool ColourFleaBannedWeapons { get; set; } = false;
    public bool ShowFleaStatusForWeapons { get; set; } = true;
    public bool ShowFleaPriceForWeapons { get; set; } = true;
    public double BadWeaponMaxValue { get; set; } = 20000;
    public double PoorWeaponMaxValue { get; set; } = 40000;
    public double FairWeaponMaxValue { get; set; } = 60000;
    public double GoodWeaponMaxValue { get; set; } = 80000;
    public double VeryGoodWeaponMaxValue { get; set; } = 100000;

    public bool ColourArmours { get; set; } = true;
    public bool ColourFleaBannedArmour { get; set; } = true;
    public bool ShowFleaStatusForArmour { get; set; } = true;
    public bool ShowFleaPriceForArmour { get; set; } = true;
    public int BadArmourMaxPlateClass { get; set; } = 1;
    public int PoorArmourMaxPlateClass { get; set; } = 2;
    public int FairArmourMaxPlateClass { get; set; } = 3;
    public int GoodArmourMaxPlateClass { get; set; } = 4;
    public int VeryGoodArmourMaxPlateClass { get; set; } = 5;

    public string BadColour { get; set; } = "#404040";
    public string PoorColour { get; set; } = "#a3a3a3";
    public string FairColour { get; set; } = "#0c3b08";
    public string GoodColour { get; set; } = "#08083b";
    public string VeryGoodColour { get; set; } = "#590b5e";
    public string ExceptionalColour { get; set; } = "#5e470b";
    public string FleaBannedColour { get; set; } = "#660415";

    internal ItemValuationModConfig Copy() => (ItemValuationModConfig)MemberwiseClone();
}
