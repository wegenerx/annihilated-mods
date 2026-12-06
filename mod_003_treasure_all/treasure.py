"""Collect all three rewards from the Dungeon treasure selection."""

from struct import pack


TREASURE_CALL = 0xA8C370
ORIGINAL_CALL = "e8 eb fc fc ff"
TREASURE_UNWIND = bytes.fromhex("01 04 01 00 04 c2 00 00")


def emit_treasure_hook(code):
    code.label("treasure_completion")
    # SetCustomVariable.ExecuteAsync keeps the command in RBX. The
    # PlaybackSpot is embedded at +0x38. Match only Dungeon line 1158,
    # where the game resets treasureReinforceCount after awarding the pick.
    code.emit("81 7b 50 86 04 00 00")
    code.branch("0f 85", "treasure_vanilla")
    code.emit("48 8b 43 48 48 85 c0")
    code.branch("0f 84", "treasure_vanilla")
    code.emit("83 78 10 07")
    code.branch("0f 85", "treasure_vanilla")
    code.emit("49 ba " + "Dung".encode("utf-16le").hex())
    code.emit("4c 39 50 14")
    code.branch("0f 85", "treasure_vanilla")
    code.emit("81 78 1c " + "eo".encode("utf-16le").hex())
    code.branch("0f 85", "treasure_vanilla")
    code.emit("66 83 78 20 6e")
    code.branch("0f 85", "treasure_vanilla")

    code.label("grant_treasure")
    code.emit("48 83 ec 68 48 89 54 24 20 48 89 4c 24 28")
    code.rip("48 8d 0d", 0x4160878)  # Engine.GetService<ItemService> MethodInfo
    code.rip("e8", 0x3DDDC0)
    code.rip("48 8b 0d", 0x4160878)
    code.rip("e8", 0xCD7B10)
    code.emit("48 85 c0")
    code.branch("0f 84", "treasure_done")
    code.emit("48 89 44 24 30 48 83 78 10 00")  # ItemService.customVariableManager
    code.branch("0f 84", "treasure_done")

    def get_variable(label):
        code.branch("48 8d 0d", label)
        code.rip("e8", 0x436560)       # il2cpp_string_new
        code.emit("48 89 c2 48 8b 4c 24 30 45 31 c0")
        code.rip("e8", 0x7435B0)      # ItemService's raw variable accessor
        code.emit("48 85 c0")
        code.branch("0f 84", "treasure_done")

    get_variable("treasure_original_index")
    code.emit("83 78 10 00")
    code.branch("0f 84", "treasure_done")
    code.emit("0f b7 40 14 83 e8 31 83 f8 08")
    code.branch("0f 87", "treasure_done")  # Require a successful original add.
    get_variable("treasure_selected_index")
    code.emit("83 78 10 01")
    code.branch("0f 85", "treasure_done")
    code.emit("0f b7 40 14 83 e8 30 83 f8 02")
    code.branch("0f 87", "treasure_done")
    code.emit("89 44 24 40")
    get_variable("treasure_resource_set")
    code.emit("48 89 44 24 38 48 89 c1 31 d2")
    code.rip("e8", 0x4E25B0)           # GetSplitLength
    code.emit("83 f8 03")
    code.branch("0f 85", "treasure_done")

    get_variable("treasure_reinforce_count")
    code.emit("83 78 10 00")
    code.branch("0f 84", "treasure_done")
    code.emit("66 83 78 14 30 0f 95 c0 88 44 24 44")
    code.branch("0f 84", "treasure_names")
    code.emit("48 8b 44 24 30 48 8b 80 08 01 00 00 48 85 c0")
    code.branch("0f 84", "treasure_done")
    code.emit("83 78 18 03")           # Reinforcement data is indexed by option.
    code.branch("0f 85", "treasure_done")

    code.label("treasure_names")
    for index in range(3):
        code.emit("48 8b 4c 24 38 ba " + pack("<I", index).hex() + " 45 31 c0")
        code.rip("e8", 0x4E2610)      # GetSplitValue
        code.emit("48 85 c0")
        code.branch("0f 84", "treasure_done")
        code.emit("83 78 10 00")
        code.branch("0f 84", "treasure_done")
        code.emit(f"48 89 44 24 {0x48 + index * 8:02x}")

    for index in range(3):
        next_reward = f"treasure_after_{index}"
        normal_reward = f"treasure_normal_{index}"
        code.emit(f"83 7c 24 40 {index:02x}")
        code.branch("0f 84", next_reward)
        code.emit(f"48 8b 4c 24 30 48 8b 54 24 {0x48 + index * 8:02x}")
        code.emit("80 7c 24 44 00")
        code.branch("0f 84", normal_reward)
        code.emit("41 b8 " + pack("<I", index).hex() + " 45 31 c9")
        code.rip("e8", 0x739C00)      # AddTreasureItemBySlot
        code.branch("e9", next_reward)
        code.label(normal_reward)
        code.emit("45 31 c0")
        code.rip("e8", 0x739410)      # AddItem
        code.label(next_reward)

    code.label("treasure_done")
    code.emit("48 8b 4c 24 28 48 8b 54 24 20 48 83 c4 68")
    code.rip("e9", 0xA5C060)          # Displaced original builder call.
    code.label("grant_treasure_end")
    code.label("treasure_vanilla")
    code.rip("e9", 0xA5C060)
    for label, name in (
        ("treasure_original_index", "itemAddedIndex"),
        ("treasure_selected_index", "treasureSelectedIdx"),
        ("treasure_resource_set", "getItemResourceNameSet"),
        ("treasure_reinforce_count", "treasureReinforceCount"),
    ):
        code.label(label)
        code.data.extend(name.encode("ascii") + b"\0")
