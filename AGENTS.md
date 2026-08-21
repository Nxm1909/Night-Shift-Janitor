# Project Git Policy

- Do not run Git commands that modify the working tree, index, history, branches, tags, or remotes.
- Read-only Git inspection commands are allowed when needed.
- The user exclusively handles staging, committing, pushing, pulling, merging, rebasing, and other Git mutations.

# Mandatory Unity Asset Layout

- Before creating or moving any folder or asset under `Assets/`, read `PROJECT_STRUCTURE.md` and inspect the current directory tree. Do not rely on a previous chat, a screenshot, or memory alone.
- Reuse the closest existing category before creating a new folder. If no canonical destination is clear, ask the user before creating one.
- All project-owned game content belongs under `Assets/_Project/`. Never create duplicate project-owned roots such as `Assets/Scripts/`, `Assets/Prefabs/`, `Assets/Materials/`, or `Assets/Scenes/`.
- Project C# scripts belong under `Assets/_Project/Scripts/` and should use the existing categories `Core`, `Gameplay`, `UI`, or `Utilities` where applicable.
- Save-system files belong in `Assets/_Project/Scripts/Save/`. The path `Assets/Scripts/Save/` is invalid for this project.
- `Assets/Plugins/` and `Assets/ThirdParty/` are reserved for external packages that require those locations; they are not general project-content folders.
- Existing Unity/template-managed items at the `Assets/` root (including `Scenes`, `Settings`, `TutorialInfo`, `InputSystem_Actions.inputactions`, and `Readme.asset`) are legacy or generated content. Do not add new project-owned content there, and do not move or delete them unless the user explicitly requests that migration.
- Move Unity assets through the Unity Project window whenever possible so their `.meta` files and GUIDs are preserved. Never move a Unity asset without its matching `.meta` file.
- Before applying a folder-structure change, state the exact source and destination paths. Afterward, verify that no unintended duplicate top-level folder was created.
- Treat `PROJECT_STRUCTURE.md` as the repository's detailed layout and repair guide. Update it when the user approves a permanent structure change.

# Skill Selection Policy

- Before starting any task, inspect the names and descriptions of all available skills and decide which skills apply to the user's request.
- Load and follow the full `SKILL.md` for every skill that clearly applies.
- Use the smallest sufficient set of relevant skills. Do not load unrelated skills.
- If the user explicitly names a skill, always load and follow it.
- Before taking task actions, briefly state which skills were selected, why they apply, and the order in which they will be used.

## Coding Tasks

- Always load and follow `ponytail` for code generation, code editing, debugging, refactoring, code review, architecture, and dependency decisions.
- For Unity C# work, always also load and follow `unity-csharp-scripting`.
- Additionally load the matching Unity domain skills when applicable:
  - Input Actions, `PlayerInput`, control schemes, or rebinding: `unity-input-system`.
  - `Rigidbody`, colliders, triggers, collision layers, raycasts, or joints: `unity-physics`.
  - Animator Controllers, transitions, blend trees, animation layers, or IK: `unity-animation`.
  - `ScriptableObject` data, event channels, runtime sets, or data-driven architecture: `unity-scriptableobjects`.
  - NavMesh baking, `NavMeshAgent`, pathfinding, chasing, or dynamic obstacles: `unity-navmesh`.
  - Player builds, build settings, IL2CPP, managed stripping, Addressables, or CI builds: `unity-build-pipeline`.
- When a request spans multiple domains, load all matching skills and apply them together.
- If no installed skill applies, proceed normally and state that no project skill was selected.
