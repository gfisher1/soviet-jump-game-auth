using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EPB.Networking.Economy;
using PlayFab.ClientModels;
using PlayFab.Internal;

namespace Sjg.Auth
{
    /// <summary>
    /// FIX: "It locks you to only one character."
    ///
    /// Offline there is no PlayFab economy, so <c>PlayFabEconomy._items</c> is empty.
    /// That means the game has no skins or palettes to offer, the character/customize
    /// UI cannot populate, and the player is stuck with whatever default skin
    /// <c>PlayerObject.AssignDefaultSkin</c> happened to pick.
    ///
    /// We rebuild a local catalog from the game's own assets
    /// (<c>DefaultSkinManager.FullSkinPool</c>): one <see cref="Skin"/> per
    /// <c>PlayerSkinAsset</c>, plus a default <see cref="Palette"/> for each, and
    /// inject it into the economy. We also make sure a skin is equipped, and expose
    /// <see cref="CycleSkin"/> so the player can switch characters (bound to a hotkey
    /// by default) even if the shop UI still needs the live services.
    /// </summary>
    internal static class CharacterUnlock
    {
        private static FieldInfo _itemsField;
        private static bool _installed;

        internal static void Install()
        {
            if (_installed) return;
            var mgr = DefaultSkinManager.Instance;
            if (mgr == null || mgr.FullSkinPool == null)
            {
                AuthPlugin.Log.LogWarning("CharacterUnlock: DefaultSkinManager not ready yet.");
                return;
            }
            try
            {
                var skins = mgr.FullSkinPool.Skins;
                if (skins == null || skins.Count == 0)
                {
                    AuthPlugin.Log.LogWarning("CharacterUnlock: no skins in the full pool.");
                    return;
                }

                var economy = SingletonMonoBehaviour<PlayFabEconomy>.Instance;
                if (economy == null)
                {
                    AuthPlugin.Log.LogWarning("CharacterUnlock: PlayFabEconomy not ready yet.");
                    return;
                }

                if (_itemsField == null)
                    _itemsField = typeof(PlayFabEconomy).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);

                var items = _itemsField.GetValue(economy) as List<Item>;
                if (items == null)
                {
                    items = new List<Item>();
                    _itemsField.SetValue(economy, items);
                }

                int added = 0;
                foreach (var skinAsset in skins)
                {
                    if (skinAsset == null || string.IsNullOrEmpty(skinAsset.PlayfabItemId)) continue;
                    bool exists = false;
                    foreach (var it in items)
                        if (it != null && it.ItemId == skinAsset.PlayfabItemId) { exists = true; break; }
                    if (exists) continue;

                    items.Add(new Skin(new CatalogItem
                    {
                        ItemId = skinAsset.PlayfabItemId,
                        DisplayName = skinAsset.name,
                        ItemClass = PlayFabEconomy.SKINS_CLASS_NAME,
                        CatalogVersion = PlayFabEconomy.ITEMS_CATALOG_NAME,
                        CustomData = "{}"
                    }));

                    items.Add(new Palette(new CatalogItem
                    {
                        ItemId = skinAsset.PlayfabItemId + "_Palette0",
                        DisplayName = "Default",
                        ItemClass = PlayFabEconomy.PALETTES_CLASS_NAME,
                        CatalogVersion = PlayFabEconomy.ITEMS_CATALOG_NAME,
                        CustomData = "{\"AssociatedSkin\":\"" + skinAsset.PlayfabItemId + "\",\"PaletteIndex\":0}"
                    }));
                    added++;
                }

                _installed = true;
                AuthPlugin.Log.LogInfo($"CharacterUnlock: injected {added} skins + palettes into the local economy.");

                EnsureEquipped();
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("CharacterUnlock failed: " + e);
            }
        }

        private static void EnsureEquipped()
        {
            try
            {
                var mgr = SingletonMonoBehaviour<PlayFabManager>.Instance;
                if (mgr == null || mgr.CurrentPlayer == null) return;
                string current = mgr.CurrentPlayer.GetSetting("CurrentSkin");
                if (!string.IsNullOrEmpty(current)) return;

                var first = DefaultSkinManager.Instance.DefaultSkins.FirstOrDefault()
                            ?? DefaultSkinManager.Instance.FullSkinPool.Skins.FirstOrDefault();
                if (first == null) return;

                mgr.CurrentPlayer.SetSetting("CurrentSkin", first.PlayfabItemId);
                AuthPlugin.Log.LogInfo("CharacterUnlock: equipped default skin " + first.PlayfabItemId + ".");
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogWarning("CharacterUnlock.EnsureEquipped: " + e.Message);
            }
        }

        /// <summary>Cycle the local player's equipped character to the next available skin.</summary>
        internal static void CycleSkin()
        {
            try
            {
                Install();
                var mgr = SingletonMonoBehaviour<PlayFabManager>.Instance;
                var machine = PlayerMachine.ControllerPlayer;
                if (mgr == null || mgr.CurrentPlayer == null || machine == null) return;

                var skins = DefaultSkinManager.Instance.FullSkinPool.Skins;
                if (skins == null || skins.Count == 0) return;

                string current = mgr.CurrentPlayer.GetSetting("CurrentSkin");
                int idx = skins.FindIndex(s => s != null && s.PlayfabItemId == current);
                int next = (idx + 1) % skins.Count;
                string nextId = skins[next].PlayfabItemId;

                mgr.CurrentPlayer.SetSetting("CurrentSkin", nextId);
                machine.SkinID = nextId;
                machine.OnSkinIDValueChanged();
                AuthPlugin.Log.LogInfo("CharacterUnlock: switched to skin " + nextId + ".");
            }
            catch (Exception e)
            {
                AuthPlugin.Log.LogError("CycleSkin failed: " + e);
            }
        }
    }
}
