# CLAUDE.md

Guidance for Claude when working in this repository.

## Project overview

**NeuroViz** is an interactive 3D brain anatomy platform built in Unity. Users rotate around the brain, look at cross-sections and internal views, and click a brain area to read what it does (including internal structures such as the limbic system). There is also an MNI-coordinate marker tool. A web build is live at https://atifm.com/neuroviz/index.html.

## Repository layout

```
neuroviz/
├── NeuroViz-Unity/        # The Unity project (open this folder in Unity Hub)
│   ├── Assets/
│   │   ├── Scripts/       # Project C# code (main place to make changes)
│   │   ├── Data/          # BrainArea enum, BrainAreaDatabase ScriptableObject + BrainDatabase.asset
│   │   ├── BrainModels/   # Brain meshes (human-brain.glb, Z_Anatomy), brain materials/textures
│   │   ├── Materials/     # Highlight/colour materials (Red, Blue, Marker, etc.)
│   │   ├── RenderTextures/# Front/Side/Top view render textures
│   │   ├── Scenes/v1/     # BrainAreasViewer.unity = main scene (only scene in build settings)
│   │   ├── Scenes/v2/     # In-progress v2 scenes
│   │   ├── QuickOutline/  # Third-party (Asset Store), don't modify
│   │   ├── VRTemplateAssets/, XR/, XRI/, Samples/, TextMesh Pro/  # Unity template/package content, don't modify
│   └── Packages/manifest.json
├── NeurologyModel/        # Source 3D model files (human-brain.glb, neurology.zip)
├── README.md
└── Neuroviz-GIF.gif
```

## Tech stack

- **Unity 6** (`6000.0.69f1`, see `ProjectSettings/ProjectVersion.txt`), started from the VR template
- **URP** (Universal Render Pipeline 17)
- **Input System** (new). Use `Mouse.current` / `Keyboard.current` or Input Actions, not the legacy `Input` class
- **XR Interaction Toolkit 3.1**, **XR Hands**, **OpenXR**: present from the VR template; the current interaction is desktop mouse/keyboard
- **glTFast** for `.glb` model import
- **TextMeshPro** for UI text
- **QuickOutline** (Asset Store) for selection outlines

## Architecture

- **`BrainStateManager`** (singleton, `NeuroViz` namespace): global state. Tracks the selected `ClickableBrainArea`, the view state (`Default`, `Cross_Section`, `Internal`) done by toggling cerebrum/cerebellum GameObjects, loads descriptions from `BrainAreaDatabase` into a dictionary, and re-focuses the brain.
- **`UIManager`** (singleton): shows the area title and description panel. *It also currently handles the mouse raycast for clicking brain areas (there's a TODO to move this out).*
- **`ClickableBrainArea`**: sits on each selectable mesh. Holds its `BrainArea` enum value and the `onClick` / `onClickAway` UnityEvents, and swaps to the highlight material while selected.
- **`CameraController`**: Unity-editor-style camera. Middle mouse pans, right mouse rotates, and right mouse + WASD/QE moves.
- **`MNIManager`**: places a marker at MNI coordinates from three sliders, with the Anterior Commissure as the origin. The brain is scaled 10×, so 1 MNI mm = 0.01 Unity units. MNI Y/Z map to Unity Z/Y.
- **Data flow:** the `BrainArea` enum → `BrainAreaData` entries in `Data/BrainDatabase.asset` → loaded by `BrainStateManager` → shown by `UIManager`.
- `BrainAreaDescriptor` and `BrainRegionHierarchies` are early stubs.

### Adding a new brain area

1. Add a value to the `BrainArea` enum (`Assets/Data/BrainArea.cs`). **Add it at the end.** Unity serializes enums as ints, so inserting in the middle silently remaps existing assets and components.
2. Add a matching entry (short and long description) in `BrainDatabase.asset`.
3. Add `ClickableBrainArea` (plus a collider and, optionally, `Outline`) to the mesh in the scene and set its enum.

### Region hierarchy and drill-down (v2, Z-Anatomy model)

`ClickableBrainArea` and `BrainArea` above belong to the v1 system (`BrainAreasViewer` scene). The v2 drill-down system uses:

- **`Assets/Data/BrainRegionHierarchy.txt`**: the source of truth for the anatomical tree (Cerebrum > Left Hemisphere > Temporal Lobe > Auditory Cortex > meshes). It's indented text: `Group :: description` creates a group, and `- Mesh name` places an existing mesh. Edit this file instead of rearranging the hierarchy by hand.
- **`Assets/Scripts/Editor/BrainHierarchyOrganizer.cs`**: with the brain root (`FBX_CentralNervousSystem`) selected, run **NeuroViz > Brain Hierarchy > Organize Selected Brain**. It reparents meshes to match the outline, adds `BrainRegion` + `MeshCollider` components, syncs group names and descriptions from the outline, and adds a `BrainRegionNavigator` if there isn't one. It's safe to re-run and undoable in one step.
- **`BrainRegion`**: on every group and mesh. Sub-regions are the nearest `BrainRegion` descendants.
- **`BrainRegionNavigator`** (singleton): left click focuses a region and colours its sub-regions using `MaterialPropertyBlock` `_BaseColor` tints (no material instances). Esc/Backspace goes up a level. Regions outside the focus are dimmed, hidden or left normal. A mesh with nested parts (e.g. Lentiform nucleus > Putamen) hides itself when focused.
- **`BrainRegionPanel`**: optional UI with title, breadcrumb, description, a back button, and one coloured button per sub-region.

## Coding conventions

Follow the style already in `Assets/Scripts`:

- Put new project code in the `NeuroViz` namespace (`MNIManager`, `BrainAreaDescriptor` and `BrainRegionHierarchies` aren't in it yet).
- Add XML doc comments (`/// <summary>`) on classes, public members and important private fields. Use `<br/>` for line breaks.
- Public fields are camelCase and private fields are camelCase or `_camelCase`. Constants are `UPPER_SNAKE_CASE`. Enum values are `Pascal_Snake` (e.g. `Left_Amygdala`), because `ToString()` currently feeds the UI title.
- Singletons use the `Instance { get; private set; }` + `Awake()` guard pattern.
- UI buttons call public methods with `int` arguments where an enum would be used (Unity's `onClick` can't pass enums).
- Leave a `// TODO:` comment for known refactors instead of doing big unrelated rewrites.

## Working rules for Claude

- **Edit only project code** (`Assets/Scripts`, `Assets/Data`) unless asked otherwise. Don't touch third-party or template folders (`QuickOutline`, `VRTemplateAssets`, `XR*`, `Samples`, `TextMesh Pro`).
- **Don't hand-edit `.unity`, `.prefab`, `.asset` or `.meta` YAML** unless explicitly asked. Describe the Inspector or scene changes for me to do in the editor instead. Never delete or regenerate `.meta` files, because GUIDs keep references intact.
- **Ignore generated folders:** `Library/`, `Temp/`, `obj/`, `Logs/`, `UserSettings/`, `.vs/`, and the `*.csproj` / `*.sln` files.
- There's no CLI build or test setup. Verify by reasoning about compile errors, and say what to test in Play mode.
- When renaming a serialized field, use `[FormerlySerializedAs("oldName")]` so Inspector values aren't lost.
- Git uses **LFS** for binaries (models, images, audio; see `.gitattributes`) and UnityYAMLMerge for scenes/prefabs. Don't commit build output.

## Known issues and notes

- The README lists Unity `6000.0.51f1` and a `NeuroViz-Blender/` folder. The project is actually on `6000.0.69f1`, and model source files are in `NeurologyModel/`.
- Clicking is done inside `UIManager.Update()`. A dedicated input or selection handler is a planned refactor.
- `BrainStateManager.redMaterial` drives the highlight. There's a TODO to move this into `ClickableBrainArea`.
