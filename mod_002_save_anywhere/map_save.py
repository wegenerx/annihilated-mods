"""Keep the native Save button available during the next-battle choice."""

from struct import pack, pack_into, unpack_from
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "mod_003_treasure_all"))
from treasure import ORIGINAL_CALL, TREASURE_CALL, TREASURE_UNWIND, emit_treasure_hook


CODE_RVA = 0x4A6C000
DATA_RVA = 0x4D0F000
READY = DATA_RVA
F5_HELD = DATA_RVA + 1
ORIGINAL_IGNORE = DATA_RVA + 2
ORIGINAL_ALPHA = DATA_RVA + 4
MAP_ROOT = DATA_RVA + 8
SAVE_TRANSFORM = DATA_RVA + 16
ACTIVE_GROUP = DATA_RVA + 24
HUD_BUTTON = DATA_RVA + 32
SCAN_DELAY = DATA_RVA + 40
LOAD_TRANSFORM = DATA_RVA + 48
MENU_VISIBLE = DATA_RVA + 56
MENU_GUARD = DATA_RVA + 57
HUD_REFRESH = DATA_RVA + 58
MENU_DEADLINE = DATA_RVA + 60
MODAL_TYPE = 0x41A2020
CHOICE_SESSION_TYPE = 0x41AFC48


def align(value, boundary):
    return (value + boundary - 1) & -boundary


def relative(opcode, rva, target):
    return opcode + pack("<i", target - (rva + len(opcode) + 4))


class NativeCode:
    def __init__(self, rva):
        self.rva = rva
        self.data = bytearray()
        self.labels = {}
        self.branches = []

    @property
    def address(self):
        return self.rva + len(self.data)

    def emit(self, instructions):
        self.data.extend(bytes.fromhex(instructions))

    def rip(self, instructions, target):
        self.data.extend(relative(bytes.fromhex(instructions), self.address, target))

    def label(self, name):
        self.labels[name] = self.address

    def branch(self, instruction, name):
        self.branches.append((len(self.data), bytes.fromhex(instruction), name))
        self.emit(instruction + " 00 00 00 00")

    def finish(self):
        for offset, opcode, name in self.branches:
            branch = relative(opcode, self.rva + offset, self.labels[name])
            self.data[offset:offset + len(branch)] = branch
        return self.data


def build_hooks():
    code = NativeCode(CODE_RVA)

    def read_masked_root(unavailable, *, allow_empty=False):
        code.rip("48 8b 05", MODAL_TYPE)
        code.emit("48 85 c0")
        code.branch("0f 84", unavailable)
        code.emit("a8 01")  # Unresolved IL2CPP metadata has its low bit set.
        code.branch("0f 85", unavailable)
        code.emit("48 8b 80 b8 00 00 00 48 85 c0")
        code.branch("0f 84", unavailable)
        code.emit("48 8b 00 48 85 c0")
        code.branch("0f 84", unavailable)
        code.emit("48 8b 40 38 48 85 c0")  # ModalInputScope.maskedRoot
        if not allow_empty:
            code.branch("0f 84", unavailable)

    def require_map_scope(unavailable):
        code.rip("0f b6 05", READY)
        code.emit("84 c0")
        code.branch("0f 84", unavailable)
        read_masked_root(unavailable, allow_empty=True)
        code.rip("48 3b 05", MAP_ROOT)
        code.branch("0f 85", unavailable)

    def read_current_choice_session(unavailable):
        # Use the same GC-tracked static field as the game's claim handler.
        # The game can clear it without calling the regular session end method.
        code.rip("48 8b 05", CHOICE_SESSION_TYPE)
        code.emit("48 85 c0")
        code.branch("0f 84", unavailable)
        code.emit("a8 01")  # Unresolved IL2CPP metadata.
        code.branch("0f 85", unavailable)
        code.emit("48 8b 80 b8 00 00 00 48 85 c0")
        code.branch("0f 84", unavailable)
        code.emit("48 8b 00 48 85 c0")
        code.branch("0f 84", unavailable)

    def arm_menu_guard():
        code.emit("b0 01")
        code.rip("88 05", MENU_GUARD)
        code.emit("31 c0")
        code.rip("89 05", MENU_DEADLINE)

    code.label("choice_interaction")
    code.emit("48 83 ec 38")           # Preserve the fifth argument and local state.
    code.emit("48 8b 44 24 60 48 89 44 24 20 48 89 4c 24 28 44 88 44 24 30")
    code.rip("e8", 0x7BA7C0)           # ChoiceMapSpace.ApplyChoiceInputState
    code.emit("31 c0")
    code.rip("48 89 05", MAP_ROOT)
    code.emit("8a 44 24 30")           # Choice buttons must be interactable.
    code.rip("88 05", READY)
    code.emit("84 c0")
    code.branch("0f 84", "choice_return")
    read_masked_root("choice_return")
    code.emit("48 8b 4c 24 28 48 85 c9")
    code.branch("0f 84", "choice_return")
    code.emit("48 39 c1")              # Choice container can itself be the root.
    code.branch("0f 84", "capture_root")
    code.emit("48 89 44 24 30 48 89 c2 45 31 c0")
    code.rip("e8", 0x2E80B50)          # Transform.IsChildOf(maskedRoot)
    code.emit("84 c0")
    code.branch("0f 84", "choice_return")
    code.emit("48 8b 44 24 30")
    code.label("capture_root")
    code.rip("48 89 05", MAP_ROOT)
    code.label("choice_return")
    code.emit("48 83 c4 38 c3")
    code.label("choice_interaction_end")

    code.label("close_choice")
    code.emit("31 c0")                 # xor eax, eax
    code.rip("88 05", READY)
    code.rip("e9", 0xB41330)           # ModalInputScope.SetInteractionState

    code.label("save_availability")
    code.emit("53 48 83 ec 60 48 89 cb")  # push rbx; sub rsp, 0x60; mov rbx, rcx
    code.rip("e8", 0x69E1D0)           # SaveLoadButtonAvailabilitySync.ApplyAvailability
    code.rip("0f b6 05", MENU_GUARD)
    code.emit("84 c0")
    code.branch("0f 84", "refresh_huds")
    code.rip("0f b6 05", MENU_VISIBLE)
    code.emit("84 c0")
    code.branch("0f 85", "refresh_huds")
    code.emit("31 c9")
    code.rip("e8", 0x2E7C8A0)         # Time.realtimeSinceStartup
    code.emit("f3 0f 11 44 24 20")
    code.emit("31 c9")
    code.rip("e8", 0x29BEB20)         # Mouse.current
    code.emit("48 85 c0")
    code.branch("0f 84", "check_deadline")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x28DDD50)         # Mouse.leftButton
    code.emit("48 85 c0")
    code.branch("0f 84", "check_deadline")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2913EC0)         # ButtonControl.isPressed
    code.emit("84 c0")
    code.branch("0f 85", "reset_deadline")
    code.label("check_deadline")
    code.rip("8b 05", MENU_DEADLINE)
    code.emit("85 c0")
    code.branch("0f 84", "reset_deadline")
    code.emit("f3 0f 10 44 24 20")
    code.rip("0f 2e 05", MENU_DEADLINE)
    code.branch("0f 82", "refresh_huds")
    code.emit("31 c0")
    code.rip("88 05", MENU_GUARD)
    code.branch("e9", "refresh_huds")
    code.label("reset_deadline")
    code.emit("f3 0f 10 44 24 20")
    code.branch("f3 0f 58 05", "menu_settle_seconds")
    code.rip("f3 0f 11 05", MENU_DEADLINE)
    code.label("refresh_huds")
    require_map_scope("scan_buttons")
    for flag in (MENU_VISIBLE, MENU_GUARD):
        code.rip("0f b6 05", flag)
        code.emit("84 c0")
        code.branch("0f 85", "scan_buttons")
    # Some saves or UI transitions can leave map HUDs hidden.
    # Restore them on the interactive map, after any save/load overlay closes.
    code.rip("0f b6 05", HUD_REFRESH)
    code.emit("84 c0")
    code.branch("0f 84", "refresh_status")
    code.rip("fe 0d", HUD_REFRESH)
    code.branch("e9", "scan_buttons")
    code.label("refresh_status")
    code.emit("b0 1e")
    code.rip("88 05", HUD_REFRESH)
    code.rip("48 8d 0d", 0x41606D8)
    code.rip("e8", 0x3DDDC0)
    code.rip("48 8b 0d", 0x41606D8)
    code.rip("e8", 0xCD7B10)           # Engine.GetService<IUIManager>()
    code.emit("48 85 c0")
    code.branch("0f 84", "scan_buttons")
    code.emit("48 89 44 24 58")
    for label in ("map_name", "status_name"):
        next_hud = label + "_done"
        code.branch("48 8d 0d", label)
        code.rip("e8", 0x436560)
        code.emit("48 89 c2 48 8b 4c 24 58 45 31 c0")
        code.rip("e8", 0xB4BA60)          # UIManager.GetUI(string)
        code.emit("48 85 c0")
        code.branch("0f 84", next_hud)
        code.emit("80 78 78 00")
        code.branch("0f 85", next_hud)
        code.emit("48 89 c1 31 d2")
        code.rip("e8", 0xB3ECC0)           # ManagedUIExtensions.Show
        code.label(next_hud)
    code.label("scan_buttons")
    code.emit("31 c0")
    code.rip("48 89 05", LOAD_TRANSFORM)
    # Multiple prefabs have a SaveButton. The visible sidebar uses
    # ControlPanelSaveButton and VerticalLayoutGroup on the same Selectable.
    # Only dereference objects from Unity's currently enabled Selectables.
    code.rip("48 8b 05", 0x41CEF18)    # Selectable.Il2CppClass
    code.emit("48 85 c0")
    code.branch("0f 84", "return")
    code.emit("a8 01")
    code.branch("0f 85", "return")
    code.emit("48 8b 80 b8 00 00 00 48 85 c0")
    code.branch("0f 84", "return")
    code.emit("4c 8b 10 44 8b 58 08 4d 85 d2")
    code.branch("0f 84", "return")
    code.emit("45 85 db")
    code.branch("0f 84", "return")
    code.emit("4c 89 54 24 30 44 89 5c 24 38")
    code.rip("48 8b 1d", HUD_BUTTON)
    code.emit("48 85 db")
    code.branch("0f 84", "find_sidebar")
    code.label("check_sidebar")
    code.emit("41 ff cb 4b 39 5c da 20")
    code.branch("0f 84", "sidebar_ready")
    code.emit("45 85 db")
    code.branch("0f 85", "check_sidebar")
    code.label("find_sidebar")
    code.emit("31 c0")
    for address in (HUD_BUTTON, SAVE_TRANSFORM, ACTIVE_GROUP):
        code.rip("48 89 05", address)
    require_map_scope("return")
    code.rip("8b 05", SCAN_DELAY)
    code.emit("85 c0")
    code.branch("0f 84", "scan_sidebar")
    code.emit("ff c8")
    code.rip("89 05", SCAN_DELAY)
    code.branch("e9", "return")
    code.label("scan_sidebar")
    code.emit("b8 1e 00 00 00")
    code.rip("89 05", SCAN_DELAY)
    for label, local in (("save_component", "40"), ("vertical_component", "48")):
        code.branch("48 8d 0d", label)
        code.rip("e8", 0x436560)       # il2cpp_string_new
        code.emit("48 89 44 24 " + local)
    code.label("scan_next")
    code.emit("ff 4c 24 38")
    code.branch("0f 88", "return")
    code.emit("8b 44 24 38 48 8b 4c 24 30 48 8b 5c c1 20 48 85 db")
    code.branch("0f 84", "scan_next")
    for local in ("40", "48"):
        code.emit("48 89 d9 48 8b 54 24 " + local + " 45 31 c0")
        code.rip("e8", 0x2E4E9F0)      # Component.GetComponent(string)
        code.emit("48 85 c0")
        code.branch("0f 84", "scan_next")
    code.rip("48 89 1d", HUD_BUTTON)
    code.label("sidebar_ready")
    require_map_scope("restore_group")
    code.emit("48 89 d9 ba 01 00 00 00 45 31 c0")
    code.rip("e8", 0x3245770)          # Enable the visible sidebar's Save.
    code.emit("48 89 d9")
    code.emit("31 d2")
    code.rip("e8", 0x2E4FCB0)          # Component.transform
    code.emit("48 85 c0")
    code.branch("0f 84", "restore_group")
    code.emit("48 89 44 24 28")         # This button's Transform.
    code.rip("48 8d 0d", 0x419D370)
    code.rip("e8", 0x3DDDC0)           # Resolve GetComponent<CanvasGroup>.
    code.rip("48 8b 15", 0x419D370)
    code.emit("48 89 d9")
    code.rip("e8", 0xCB3C30)
    code.emit("48 85 c0")
    code.branch("0f 85", "have_group")
    code.emit("48 89 d9 31 d2")
    code.rip("e8", 0x2E4FA50)          # Component.gameObject
    code.emit("48 85 c0")
    code.branch("0f 84", "restore_group")
    code.emit("48 89 44 24 20")
    code.rip("48 8d 0d", 0x41B3658)
    code.rip("e8", 0x3DDDC0)           # Resolve AddComponent<CanvasGroup>.
    code.rip("48 8b 15", 0x41B3658)
    code.emit("48 8b 4c 24 20")
    code.rip("e8", 0xD155E0)
    code.emit("48 85 c0")
    code.branch("0f 84", "restore_group")
    code.label("have_group")
    code.emit("48 89 44 24 20")
    code.rip("48 3b 05", ACTIVE_GROUP)
    code.branch("0f 84", "record_button")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x3218660)         # CanvasGroup.ignoreParentGroups
    code.rip("88 05", ORIGINAL_IGNORE)
    code.emit("48 8b 4c 24 20 31 d2")
    code.rip("e8", 0x3218560)         # CanvasGroup.alpha
    code.rip("f3 0f 11 05", ORIGINAL_ALPHA)
    code.emit("48 8b 4c 24 20")
    code.rip("48 89 0d", ACTIVE_GROUP)
    code.emit("ba 01 00 00 00 45 31 c0")
    code.rip("e8", 0x32189B0)         # CanvasGroup.set_ignoreParentGroups(true)
    code.label("record_button")
    code.emit("48 89 d9 31 d2 41 b8 01 00 00 00 45 31 c9")
    code.rip("e8", 0x3242E50)         # Show the normal Selectable state immediately.
    code.emit("48 8b 4c 24 20 b8 00 00 80 3f 66 0f 6e c8 45 31 c0")
    code.rip("e8", 0x32187F0)         # CanvasGroup.set_alpha(1)
    code.emit("48 8b 44 24 28")
    code.rip("48 89 05", SAVE_TRANSFORM)
    # The visible load button is the sibling of the visible save button.
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2E7F320)          # Transform.parent
    code.emit("48 85 c0")
    code.branch("0f 84", "hotkey")
    code.emit("48 89 44 24 50")
    code.branch("48 8d 0d", "load_name")
    code.rip("e8", 0x436560)
    code.emit("48 89 c2 48 8b 4c 24 50 45 31 c0")
    code.rip("e8", 0x2E7EBE0)          # Transform.Find("LoadButton")
    code.emit("48 85 c0")
    code.branch("0f 84", "hotkey")
    code.emit("48 89 44 24 50")
    code.branch("48 8d 0d", "button_component")
    code.rip("e8", 0x436560)
    code.emit("48 89 c2 48 8b 4c 24 50 45 31 c0")
    code.rip("e8", 0x2E4E9F0)          # Component.GetComponent("LabeledButton")
    code.emit("48 85 c0")
    code.branch("0f 84", "hotkey")
    code.emit("48 89 44 24 58 48 89 c1 31 d2")
    code.rip("e8", 0x2E4DBA0)          # Behaviour.isActiveAndEnabled
    code.emit("84 c0")
    code.branch("0f 84", "hotkey")
    code.emit("48 8b 44 24 50")
    code.rip("48 89 05", LOAD_TRANSFORM)
    code.emit("48 8b 4c 24 58 45 31 c0 ba 01 00 00 00")
    code.rip("e8", 0x3245770)          # Selectable.interactable = true
    code.branch("e9", "hotkey")

    code.label("restore_group")
    code.emit("31 c0")
    code.rip("48 89 05", SAVE_TRANSFORM)
    code.rip("48 87 05", ACTIVE_GROUP)  # Detach our override before restoring.
    code.emit("48 85 c0")
    code.branch("0f 84", "hotkey")
    code.emit("48 89 44 24 20 48 89 d9 48 85 c9")
    code.branch("0f 84", "hotkey")
    code.rip("48 8b 15", 0x419D370)
    code.rip("e8", 0xCB3C30)          # Resolve the group attached to the current button.
    code.emit("48 3b 44 24 20")        # The saved address is used only for comparison.
    code.branch("0f 85", "hotkey")
    code.emit("48 89 c1")
    code.rip("0f b6 15", ORIGINAL_IGNORE)
    code.emit("45 31 c0")
    code.rip("e8", 0x32189B0)

    code.emit("48 8b 4c 24 20 45 31 c0")
    code.rip("f3 0f 10 0d", ORIGINAL_ALPHA)
    code.rip("e8", 0x32187F0)

    code.label("hotkey")
    require_map_scope("return")
    for flag in (MENU_VISIBLE, MENU_GUARD):
        code.rip("0f b6 05", flag)
        code.emit("84 c0")
        code.branch("0f 85", "release")
    code.emit("31 c9")
    code.rip("e8", 0x2DCC300)         # Application.isFocused
    code.emit("84 c0")
    code.branch("0f 84", "return")
    code.emit("31 c9")
    code.rip("e8", 0x29BD720)          # Keyboard.current
    code.emit("48 85 c0")
    code.branch("0f 84", "return")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x29BD9B0)          # Keyboard.f5Key
    code.emit("48 85 c0")
    code.branch("0f 84", "return")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2913F90)          # ButtonControl.wasPressedThisFrame
    code.emit("84 c0")
    code.branch("0f 85", "open_save")
    code.emit("31 c9")
    code.rip("e8", 0x29BEB20)          # Mouse.current
    code.emit("48 85 c0")
    code.branch("0f 84", "release")
    code.emit("48 89 44 24 20 48 89 c1 31 d2")
    code.rip("e8", 0x28DDD50)          # Mouse.leftButton
    code.emit("48 85 c0")
    code.branch("0f 84", "release")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2914090)          # wasReleasedThisFrame
    code.emit("84 c0")
    code.branch("0f 84", "release")
    code.emit("48 8b 4c 24 20 31 d2")
    code.rip("e8", 0x2896970)          # Pointer.position
    code.emit("48 85 c0")
    code.branch("0f 84", "release")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2946A70)          # Boxed Vector2, sampled only on click.
    code.emit("48 85 c0")
    code.branch("0f 84", "release")
    code.emit("48 8b 50 10 48 89 54 24 20")  # Boxed screen position.
    code.emit("48 89 d9 31 d2")
    code.rip("e8", 0xA2DDB0)           # Selectable.targetGraphic
    code.emit("48 85 c0")
    code.branch("0f 84", "overlay_camera")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x2FCB110)          # Graphic.canvas
    code.emit("48 85 c0")
    code.branch("0f 84", "overlay_camera")
    code.emit("48 89 c1 31 d2")
    code.rip("e8", 0x321CF20)          # Nested canvases inherit the root camera.
    code.emit("48 85 c0")
    code.branch("0f 84", "overlay_camera")
    code.emit("48 89 44 24 28 48 89 c1 31 d2")
    code.rip("e8", 0x321CCC0)          # Canvas.renderMode
    code.emit("85 c0")
    code.branch("0f 84", "overlay_camera")
    code.emit("48 8b 4c 24 28 31 d2")
    code.rip("e8", 0x321D6A0)          # Canvas.worldCamera
    code.emit("49 89 c0")
    code.branch("e9", "hit_test")
    code.label("overlay_camera")
    code.emit("45 31 c0")
    code.label("hit_test")
    code.emit("4c 89 44 24 28")         # Preserve the event camera between tests.
    for transform, label in ((SAVE_TRANSFORM, "open_save"), (LOAD_TRANSFORM, "open_load")):
        code.rip("48 8b 0d", transform)
        code.emit("48 85 c9")
        next_test = label + "_miss"
        code.branch("0f 84", next_test)
        code.emit("48 8b 54 24 20 4c 8b 44 24 28 45 31 c9")
        code.rip("e8", 0x321FAE0)
        code.emit("84 c0")
        code.branch("0f 85", label)
        code.label(next_test)
    code.branch("e9", "release")

    code.label("open_save")
    code.emit("c7 44 24 38 02 00 00 00")
    code.branch("e9", "open_menu")
    code.label("open_load")
    code.emit("c7 44 24 38 01 00 00 00")
    code.label("open_menu")
    code.emit("b0 01")
    code.rip("86 05", F5_HELD)
    code.emit("84 c0")
    code.branch("0f 85", "return")
    # Use the same UI service, presentation mode and Show call as the native
    # ControlPanelSaveButton. Map input can swallow a normal Unity Button event.
    for info in (0x41606D8, 0x41E15E0, 0x4169648):
        code.rip("48 8d 0d", info)
        code.rip("e8", 0x3DDDC0)
    code.rip("48 8b 0d", 0x41606D8)
    code.rip("e8", 0xCD7B10)           # Engine.GetService<IUIManager>()
    code.emit("48 85 c0")
    code.branch("0f 84", "return")
    code.emit("48 89 c2")
    code.rip("48 8b 0d", 0x41E15E0)
    code.rip("e8", 0x0031F0)           # UI manager's native save/load UI lookup.
    code.emit("48 85 c0")
    code.branch("0f 84", "return")
    code.emit("80 78 78 00")           # ScriptableUIBehaviour.Visible
    code.branch("0f 85", "return")
    code.emit("48 89 44 24 20")
    arm_menu_guard()
    code.emit("4c 8b 44 24 20 b9 01 00 00 00 44 8b 4c 24 38")
    code.rip("48 8b 15", 0x4169648)
    code.rip("e8", 0x0034F0)
    code.emit("48 8b 4c 24 20 31 d2")
    code.rip("e8", 0xB3ECC0)           # ManagedUIExtensions.Show
    code.branch("e9", "return")
    code.label("release")
    code.emit("31 c0")
    code.rip("88 05", F5_HELD)
    code.label("return")
    code.emit("48 83 c4 60 5b c3")
    code.label("save_availability_end")

    code.label("allow_save_interaction")
    require_map_scope("vanilla_interaction")
    code.emit("48 85 c9")
    code.branch("0f 84", "vanilla_interaction")
    code.rip("48 3b 0d", SAVE_TRANSFORM)
    code.branch("0f 84", "vanilla_interaction_allow")
    code.rip("48 3b 0d", LOAD_TRANSFORM)
    code.branch("0f 85", "vanilla_interaction")
    code.label("vanilla_interaction_allow")
    code.emit("b0 01 c3")
    code.label("vanilla_interaction")
    code.emit("48 89 5c 24 10")
    code.rip("e9", 0xB3F1C5)

    code.label("skip_save_mask")
    require_map_scope("vanilla_mask")
    code.emit("48 85 d2")
    code.branch("0f 84", "vanilla_mask")
    code.rip("48 3b 15", SAVE_TRANSFORM)
    code.branch("0f 84", "vanilla_mask_allow")
    code.rip("48 3b 15", LOAD_TRANSFORM)
    code.branch("0f 85", "vanilla_mask")
    code.label("vanilla_mask_allow")
    code.emit("c3")                    # Scope.AddMask is void.
    code.label("vanilla_mask")
    code.emit("48 89 5c 24 18")
    code.rip("e9", 0xB3EDB5)

    # Arm as soon as the visibility change is requested, then restart after
    # the actual show/hide event and any save operation. Use elapsed time
    # because ApplyAvailability can run repeatedly in the same frame.
    code.label("menu_change")
    arm_menu_guard()
    code.emit("48 89 5c 24 08")
    code.rip("e9", 0xA37885)
    code.label("menu_visibility")
    code.rip("88 15", MENU_VISIBLE)
    arm_menu_guard()
    code.emit("48 89 5c 24 08")
    code.rip("e9", 0xA38875)
    code.label("menu_disable")
    arm_menu_guard()
    code.rip("88 05", MENU_VISIBLE)
    code.emit("40 53 48 83 ec 20")
    code.rip("e9", 0xA394E6)
    for name, resume in (("save_slot_request", 0xA381D5), ("save_finished", 0xA37F45)):
        code.label(name)
        arm_menu_guard()
        code.emit("48 89 5c 24 08")
        code.rip("e9", resume)

    for entry, original, prologue in (
        ("claim_action", 0xB39640, "40 53 48 83 ec 20"),
        ("claim_map_session", 0xB392D0, "48 89 5c 24 10"),
        ("claim_map_node", 0x7CE490, "40 53 48 83 ec 30"),
    ):
        code.label(entry)
        if entry != "claim_map_node":
            read_current_choice_session(entry + "_vanilla")
        if entry == "claim_map_session":
            code.emit("48 39 c1")
            code.branch("0f 85", entry + "_vanilla")
        for flag in (MENU_VISIBLE, MENU_GUARD):
            code.rip("0f b6 05", flag)
            code.emit("84 c0")
            code.branch("0f 85", entry + "_blocked")
        code.label(entry + "_vanilla")
        code.emit(prologue)
        code.rip("e9", original + len(bytes.fromhex(prologue)))
        code.label(entry + "_blocked")
        code.emit("31 c0 c3")

    # SaveGameAsync uses a dedicated synchronization delegate. Keep the
    # pending map selection alive when that delegate runs, but retain
    # cancellation for loading, rollback and other synchronization calls.
    code.label("cancel_for_synchronization")
    code.rip("0f b6 05", READY)
    code.emit("84 c0")
    code.branch("0f 84", "cancel_native")
    read_current_choice_session("cancel_native")
    code.emit("80 78 20 00")  # Active
    code.branch("0f 84", "cancel_native")
    code.emit("80 78 10 00")  # Already claimed
    code.branch("0f 85", "cancel_native")
    # Call-site stack + return address -> current synchronization state machine.
    code.emit("48 8b 84 24 98 01 00 00 48 8b 40 20 48 85 c0")
    code.branch("0f 84", "cancel_native")
    code.rip("4c 8d 15", 0xB36810)  # StateManager.SaveGameAsync.DoSaveAfterSync
    code.emit("4c 39 50 10")  # Delegate.method_ptr
    code.branch("0f 85", "cancel_native")
    code.emit("c3")
    code.label("cancel_native")
    code.rip("e9", 0x228D1C0)  # CancellationTokenSource.Cancel

    # The save coordinator waits for all blocking commands. Only exempt the
    # awaiting map command while its choice buttons are accepting input.
    # A waiting map choice has not executed. Preserve that fact so the
    # script player re-enters the choice when the slot is loaded.
    code.label("save_execution_state")
    code.rip("0f b6 05", READY)
    code.emit("84 c0")
    code.branch("0f 85", "pending_choice")
    code.emit("0f b6 83 e0 00 00 00")
    code.rip("e9", 0x7281BA)
    code.label("pending_choice")
    code.emit("31 c0")
    code.rip("e9", 0x7281BA)

    code.label("blocks_synchronization")
    code.emit("48 85 d2")
    code.branch("0f 84", "vanilla_sync")
    code.rip("0f b6 05", READY)
    code.emit("84 c0")
    code.branch("0f 84", "vanilla_sync")
    code.emit("48 8b 4a 18 48 85 c9")  # InFlightCommandInfo.CommandName
    code.branch("0f 84", "vanilla_sync")
    command_name = "ChoiceMapSpace"
    code.emit(f"83 79 10 {len(command_name):02x}")  # System.String.Length
    code.branch("0f 85", "vanilla_sync")
    for offset in range(0, len(command_name) * 2, 4):
        pair = command_name.encode("utf-16le")[offset:offset + 4]
        code.emit(f"81 79 {0x14 + offset:02x} {pair.hex()}")
        code.branch("0f 85", "vanilla_sync")
    code.emit("31 c0 c3")
    code.label("vanilla_sync")
    code.emit("48 83 ec 28 48 85 d2")  # displaced original prologue
    code.rip("e9", 0x769C97)
    for label, class_name in (("save_component", "ControlPanelSaveButton"),
                              ("vertical_component", "VerticalLayoutGroup"),
                              ("load_name", "LoadButton"),
                              ("button_component", "LabeledButton"),
                              ("status_name", "PlayerStatusUI"),
                              ("map_name", "MapUI")):
        code.label(label)
        code.data.extend(class_name.encode("ascii") + bytes(1))
    emit_treasure_hook(code)
    code.label("menu_settle_seconds")
    code.data.extend(pack("<f", 0.65))
    return code


SAVE_HOOKS = (
    (0x7BFF27, "e8 94 a8 ff ff", b"\xe8", "choice_interaction"),
    (0x7C001B, "e8 a0 a7 ff ff", b"\xe8", "choice_interaction"),
    (0x7C2610, "e8 ab 81 ff ff", b"\xe8", "choice_interaction"),
    (0x7C09B7, "e8 74 09 38 00", b"\xe8", "close_choice"),
    (0x69E632, "e9 99 fb ff ff", b"\xe9", "save_availability"),
    (0x7281B3, "0f b6 83 e0 00 00 00", b"\xe9", "save_execution_state"),
    (0xA38870, "48 89 5c 24 08", b"\xe9", "menu_visibility"),
    (0xA37880, "48 89 5c 24 08", b"\xe9", "menu_change"),
    (0xA394E0, "40 53 48 83 ec 20", b"\xe9", "menu_disable"),
    (0xA381D0, "48 89 5c 24 08", b"\xe9", "save_slot_request"),
    (0xA37F40, "48 89 5c 24 08", b"\xe9", "save_finished"),
    (0xB39640, "40 53 48 83 ec 20", b"\xe9", "claim_action"),
    (0xB392D0, "48 89 5c 24 10", b"\xe9", "claim_map_session"),
    (0x7CE490, "40 53 48 83 ec 30", b"\xe9", "claim_map_node"),
    (0x7670CA, "e8 f1 60 b2 01", b"\xe8", "cancel_for_synchronization"),
    (0x769C90, "48 83 ec 28 48 85 d2", b"\xe9", "blocks_synchronization"),
    (0xB3F1C0, "48 89 5c 24 10", b"\xe9", "allow_save_interaction"),
    (0xB3EDB0, "48 89 5c 24 18", b"\xe9", "skip_save_mask"),
)


def patch_map_save(image):
    """Patch the validated original build and preserve native exception unwinding."""
    native = build_hooks()
    payload = native.finish()
    payload.extend(bytes(align(len(payload), 4) - len(payload)))
    choice_unwind = CODE_RVA + len(payload)
    payload.extend(bytes.fromhex("01 04 01 00 04 62 00 00"))
    availability_unwind = CODE_RVA + len(payload)
    payload.extend(bytes.fromhex("01 05 02 00 05 b2 01 30"))
    treasure_unwind = CODE_RVA + len(payload)
    payload.extend(TREASURE_UNWIND)
    exception_rva = CODE_RVA + len(payload)

    # Extend the sorted exception table with the non-leaf wrappers. The other
    # stubs are leaf functions which leave their caller's stack intact.
    table = image[0x43CD400:0x43CD400 + 0x2A0EC4]
    payload.extend(table)
    payload.extend(pack("<III", native.labels["choice_interaction"],
                        native.labels["choice_interaction_end"], choice_unwind))
    payload.extend(pack("<III", native.labels["save_availability"],
                        native.labels["save_availability_end"], availability_unwind))
    payload.extend(pack("<III", native.labels["grant_treasure"],
                        native.labels["grant_treasure_end"], treasure_unwind))
    code_span = DATA_RVA - CODE_RVA
    if align(len(payload), 0x200) > code_span:
        raise ValueError("Map-save sections overlap.")

    def replace_branch(rva, expected, opcode, label):
        offset = rva - 0xE00
        before = bytes.fromhex(expected)
        if image[offset:offset + len(before)] != before:
            raise ValueError(f"Unexpected instruction at RVA 0x{rva:X}.")
        branch = relative(opcode, rva, native.labels[label])
        image[offset:offset + len(before)] = branch + b"\x90" * (len(before) - len(branch))

    for rva, expected, opcode, label in SAVE_HOOKS:
        replace_branch(rva, expected, opcode, label)
    replace_branch(TREASURE_CALL, ORIGINAL_CALL, b"\xe8", "treasure_completion")

    pe = unpack_from("<I", image, 0x3C)[0]
    optional = pe + 24
    section_headers = optional + unpack_from("<H", image, pe + 20)[0]
    section_count = unpack_from("<H", image, pe + 6)[0]
    new_section = section_headers + section_count * 40
    if len(image) != 0x47A9800 or section_count != 7 or any(image[new_section:new_section + 80]):
        raise ValueError("Unexpected PE section layout.")
    code_raw = code_span
    data_offset = len(image) + code_raw
    section_format = "<8s6I2HI"
    pack_into(section_format, image, new_section, b".mapsave", code_span, CODE_RVA,
              code_raw, len(image), 0, 0, 0, 0, 0x60000020)
    pack_into(section_format, image, new_section + 40, b".mapdata", 64, DATA_RVA,
              0x200, data_offset, 0, 0, 0, 0, 0xC0000040)
    pack_into("<H", image, pe + 6, 9)
    pack_into("<I", image, optional + 4, unpack_from("<I", image, optional + 4)[0] + code_raw)
    pack_into("<I", image, optional + 8, unpack_from("<I", image, optional + 8)[0] + 0x200)
    pack_into("<I", image, optional + 56, DATA_RVA + 0x1000)
    pack_into("<II", image, optional + 112 + 3 * 8, exception_rva, len(table) + 36)
    image.extend(payload)
    image.extend(bytes(code_raw - len(payload) + 0x200))

