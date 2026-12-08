# EnhancedInput.JoypadReconnectAmbiguous

A pad without a serial number connected that could belong to several players (or, with `ReconnectPolicy.Ask`, to any player who lost one of that model): the joypad index, the candidates (who lost theirs first comes first), and the player it was given to (null while it waits for `EnhancedInput.ResolveJoypadReconnect`).

Publisher: [EnhancedInput](../nodes/EnhancedInput.md).

[API delegate and parameters](xref:GodotEnhancedInput.EnhancedInput.JoypadReconnectAmbiguousEventHandler).

This is the player-based reconnect question. The user equivalent remains part of [the 4e migration](../../users-migration.md#work-remaining-in-4e).
