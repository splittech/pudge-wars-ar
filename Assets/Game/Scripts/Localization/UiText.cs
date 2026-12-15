using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Game.Localization
{
    public static class UiText
    {
        private static readonly CultureInfo RussianCulture = CultureInfo.GetCultureInfo("ru-RU");

        public static string Message(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return string.Empty;
            }

            Match protocol = Regex.Match(message, @"^Incompatible protocol: client (\d+), host (\d+)\. Update both games\.$");

            if (protocol.Success)
            {
                return Get("network.error.incompatible_protocol", protocol.Groups[1].Value, protocol.Groups[2].Value);
            }

            StringTable table = LoadTable();
            StringTableEntry entry = table.GetEntry(MessageKey(message));
            return entry == null ? message : entry.LocalizedValue;
        }

        public static string Get(string key, params object[] arguments)
        {
            StringTable table = LoadTable();
            StringTableEntry entry = table.GetEntry(key);
            string value = entry == null ? key : entry.LocalizedValue;

            if (arguments.Length == 0)
            {
                return value;
            }

            return string.Format(RussianCulture, value, arguments);
        }

        private static string MessageKey(string message)
        {
            return message switch
            {
                "Match is not playing" => "shop.purchase.not_playing",
                "Unknown hero or upgrade" => "shop.purchase.unknown",
                "Maximum upgrade level" => "shop.purchase.maximum",
                "Not enough gold" => "shop.purchase.insufficient_gold",
                "Stale session epoch" => "network.action.stale_epoch",
                "Stale request ID" => "network.action.stale_request",
                "Harpoon request already pending" => "lab.harpoon.pending",
                "Harpoon is unavailable" => "lab.harpoon.unavailable",
                "Harpoon cooldown is active" => "lab.harpoon.cooldown",
                "Invalid harpoon time or direction" => "lab.harpoon.invalid",
                "Harpoon history is unavailable" => "lab.harpoon.history",
                "No matching room. Create your own game." => "network.search.no_room",
                "Room has already started. Find another game." => "network.room.unavailable",
                "Creating game..." => "network.status.creating_game",
                "Connecting..." => "network.status.connecting",
                "Connected. Loading arena..." => "network.status.connected_loading_arena",
                "Session ended." => "network.status.session_ended",
                "Connection closed by host." => "network.error.closed_by_host",
                "Could not connect. Check the IP and Wi-Fi." => "network.error.connection_failed",
                "Could not create game." => "network.error.create_game_failed",
                "Enter an IPv4 address, e.g. 192.168.1.10" => "network.validation.ipv4_address_required",
                "Could not start connection." => "network.error.connection_start_failed",
                "Cancelled." => "network.status.cancelled",
                "Connection timed out (5 s). Check the IP and Wi-Fi." => "network.error.connection_timeout",
                "Searching on Wi-Fi... You can also join by IP." => "network.status.searching_lan",
                "LAN search unavailable. Join by IP instead." => "network.error.lan_search_unavailable",
                "Nickname must contain 2-16 characters, without control characters." => "network.validation.invalid_nickname",
                "Nickname is already in use or reserved. Choose another name." => "network.validation.nickname_taken",
                "Game is full (4 occupied or reserved slots)." => "network.error.game_full",
                "Reconnect token is invalid or expired." => "network.error.invalid_reconnect_token",
                "Previous connection is still active. Wait for its timeout, then retry." => "network.error.previous_connection_active",
                "Too many connection attempts. Retry in 10 seconds." => "network.error.connection_rate_limited",
                "Room password is incorrect or invalid." => "network.validation.invalid_room_password",
                "Authentication rejected." => "network.error.authentication_rejected",
                "Карта комнаты повреждена или превышает ограничения." => "room.error.corrupt_map",
                "Карту может отправить только хост во время размещения." => "room.error.host_submission_required",
                "На карте недостаточно свободного места для игроков." => "room.error.insufficient_spawn_space",
                "Режим выбирается до создания лобби. Создайте новую игру для смены режима." => "room.error.mode_change_requires_new_game",
                "Starting game" => "loading.status.starting_game",
                "Joining game" => "loading.status.joining_game",
                "Returning to menu" => "loading.status.returning_to_menu",
                "Loading gameplay" => "loading.status.loading_gameplay",
                "Loading main menu" => "loading.status.loading_main_menu",
                _ => message
            };
        }

        private static StringTable LoadTable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                return UnityEditor.AssetDatabase.LoadAssetAtPath<StringTable>("Assets/Game/Localization/UI_ru.asset");
            }
#endif
            return LocalizationSettings.StringDatabase.GetTable("UI");
        }
    }
}
