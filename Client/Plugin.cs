using BepInEx;
using Comfort.Common;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Utilities;
using Newtonsoft.Json;
using SPT.Common.Http;
using SPT.Reflection.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace ItemValuation.Client
{
    /// <summary>Loads the read-only valuation UI and its server price snapshot.</summary>
    [BepInPlugin("com.acidphantasm.itemvaluation.client", "Item Valuation Client", "2.1.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        private Task<Dictionary<string, double>> _pendingPrices;
        private IEftSession _session;

        // HideoutGameWorld is not a raid; its inventory still supports menu-side price checks.
        internal static bool InRaid => Singleton<GameWorld>.Instantiated
            && Singleton<GameWorld>.Instance is not HideoutGameWorld;

        private void Awake()
        {
            Instance = this;
            // A headless host has no UI and must not perform redundant market requests.
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.Keys.Any(
                id => id.IndexOf("headless", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                enabled = false;
                return;
            }
            new HoverPricePatch().Enable();
            new ItemCardPricePatch().Enable();
        }

        private void Update()
        {
            // Publish background results only on Unity's main thread. Neither UI dictionaries nor
            // EFT item objects may be mutated by the HTTP worker.
            if (_pendingPrices != null && _pendingPrices.IsCompleted)
            {
                if (_pendingPrices.IsCompletedSuccessfully)
                    Valuation.LoadPrices(_pendingPrices.Result);
                else
                    Warn("Could not load simulated-player flea prices: " +
                        _pendingPrices.Exception?.GetBaseException().Message);
                _pendingPrices = null;
            }

            var session = Session;
            if (session == null || InRaid) return;
            // The existing snapshot remains available in raid; no per-template fallback can
            // silently reintroduce trader prices or make requests from a raid tooltip.
            if (!ReferenceEquals(session, _session))
            {
                _session = session;
                Valuation.ResetTraders();
                Valuation.PrepareTraders(session);
                if (_pendingPrices == null)
                    _pendingPrices = Task.Run(() =>
                        JsonConvert.DeserializeObject<Dictionary<string, double>>(
                            RequestHandler.GetJson("/itemvaluation/getFleaPrices")));
            }
        }

        internal static IEftSession Session => ItemUiContext.Instance?.Session
            ?? ReadField<IEftSession>(MainMenu, "iEftSession");

        internal static OfflineInventoryController Inventory => MainMenu?.InventoryController;

        private static MainMenuShowOperation MainMenu =>
            ReadField<MainMenuShowOperation>(ClientAppUtils.GetMainApp(), "mainMenuControllerClass");

        /// <summary>Resolves private EFT state without depending on any other mod.</summary>
        private static T ReadField<T>(object owner, string preferredName) where T : class
        {
            if (owner == null) return null;
            for (var type = owner.GetType(); type != null; type = type.BaseType)
            {
                var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                var field = fields.FirstOrDefault(f => f.Name == preferredName
                    && typeof(T).IsAssignableFrom(f.FieldType))
                    ?? fields.FirstOrDefault(f => typeof(T).IsAssignableFrom(f.FieldType));
                if (field != null) return field.GetValue(owner) as T;
            }
            return null;
        }

        internal static void Warn(string text) => Instance?.Logger.LogWarning(text);
    }
}
