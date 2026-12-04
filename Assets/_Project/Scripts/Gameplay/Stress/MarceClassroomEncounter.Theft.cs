using System;
using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Save;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class MarceClassroomEncounter
    {
        [Serializable]
        private sealed class TheftRoom
        {
            public ClassroomHidingDoor[] doors;
            public Vector3 marcePosition;
            public Vector3 equipmentPosition;
            public float equipmentYaw;

            public bool Contains(Vector3 position) => Mathf.Abs(position.y - marcePosition.y) < 5f &&
                doors[0].BelongsToRoomAt(position);
        }

        private const string StolenCartId = "cart";
        private const float TheftBlackoutSeconds = 3f;
        private const float TheftQuestionSeconds = 2.75f;
        private const int MaxReconciliations = 2;

        [Header("Rage Theft")]
        [SerializeField] private Transform theftFloor;
        [SerializeField] private PushableCart theftCart;
        [SerializeField] private TheftRoom[] theftRooms = Array.Empty<TheftRoom>();

        private readonly List<LightSwitchInteract> _theftSwitches = new();
        private readonly Dictionary<Light, bool> _uncontrolledTheftLights = new();
        private Coroutine _theftBlackout;
        private GameObject _theftClue;
        private MissionHUD _theftHud;
        private TrashBinInteractable _theftBin;
        private CartToolSlot[] _theftSlots;
        private int _theftRoomIndex;
        private string _stolenItemId;
        private string _stolenRuntimeId;
        private Vector3 _theftCluePosition;
        private bool _theftClueFound;
        private bool _theftQuestionAsked;
        private bool _theftPlayed;
        private float _theftPromptAfter;
        private ClassroomHidingDoor _theftEntryDoor;
        [Header("Marce search call (optional voice clip)")]
        [SerializeField] private AudioClip searchCallSfx;
        [SerializeField,Min(1)] private float searchCallInterval=8;
        private float _nextSearchCall,_theftIgnoreRemaining;

        public bool IsTheftBlackoutActive => _theftBlackout != null;
        private bool HasTheftLayout => theftFloor != null && theftCart != null && theftRooms.Length != 0;
        private TheftRoom CurrentTheftRoom => theftRooms[_theftRoomIndex];
        private bool CartStolen => _stolenItemId == StolenCartId;

        private bool TryStartTheft()
        {
            var inventory = InventorySystem.Instance;
            if (inventory == null || deskBear == null || rageMarce == null || PushableCart.Active != null ||
                blackoutEncounter == null || !blackoutEncounter.PlayerOnHuntFloor)
                return false;

            foreach (var elevator in FindObjectsByType<ElevatorTeleporter>(FindObjectsSortMode.None))
                if (elevator.DoorController?.IsRideReserved == true) return false;

            var slots = _theftSlots ??= theftCart.GetComponentsInChildren<CartToolSlot>(true);
            if (slots.Length != 2 || slots[0].Item == null || slots[1].Item == null) return false;
            bool takeCart = inventory.ContainsItem(slots[0].Item) && inventory.ContainsItem(slots[1].Item);
            WorldItemPickup oldTool = null;
            if (!takeCart)
            {
                int first = UnityEngine.Random.Range(0, slots.Length);
                var pickups = FindObjectsByType<WorldItemPickup>(FindObjectsSortMode.None);
                for (int i = 0; i < slots.Length && oldTool == null; i++)
                {
                    var item = slots[(first + i) % slots.Length].Item;
                    if (inventory.ContainsItem(item)) continue;
                    oldTool = Array.Find(pickups, pickup => pickup.ItemData == item && pickup.PersistenceRoot.activeInHierarchy &&
                        !CanSeeTheftTarget(inventory, pickup.GetComponentInChildren<Renderer>()?.bounds.center ?? pickup.transform.position,
                            pickup.PersistenceRoot.transform));
                }

                if (oldTool == null || oldTool.ItemData.WorldPrefab == null) return false;
            }
            else if (CanSeeTheftTarget(inventory, theftCart.BodyCenter, theftCart.transform)) return false;

            int firstRoom = UnityEngine.Random.Range(0, theftRooms.Length);
            for (int i = 0; i < theftRooms.Length; i++)
            {
                int index = (firstRoom + i) % theftRooms.Length;
                var room = theftRooms[index];
                if (room.Contains(inventory.transform.position) || room.Contains(theftCart.BodyCenter) ||
                    (oldTool != null && room.Contains(oldTool.transform.position))) continue;
                return StartTheftInRoom(index, oldTool);
            }
            return false;
        }

        private static bool CanSeeTheftTarget(InventorySystem inventory, Vector3 target, Transform targetRoot)
        {
            var camera = inventory.GetComponentInChildren<Camera>();
            if (camera == null) return false;
            Vector3 view = camera.WorldToViewportPoint(target);
            if (view.z <= 0f || view.x < -0.05f || view.x > 1.05f || view.y < -0.05f || view.y > 1.05f)
                return false;
            return !Physics.Linecast(camera.transform.position, target, out var hit,
                       Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                   hit.transform.IsChildOf(targetRoot);
        }

        private bool StartTheftInRoom(int roomIndex, WorldItemPickup oldTool)
        {
            var room = theftRooms[roomIndex];
            Quaternion orientation = Quaternion.Euler(0f, room.equipmentYaw, 0f);
            if (oldTool == null)
            {
                _theftCluePosition = GroundBelow(theftCart.transform.position, theftCart.transform);
                theftCart.Release();
                var body = theftCart.GetComponent<Rigidbody>();
                body.position = room.equipmentPosition;
                body.rotation = orientation;
                theftCart.transform.SetPositionAndRotation(body.position, body.rotation);
                _stolenItemId = StolenCartId;
            }
            else
            {
                var replacement = Instantiate(oldTool.ItemData.WorldPrefab, room.equipmentPosition, orientation);
                var pickup = replacement.GetComponentInChildren<WorldItemPickup>(true);
                if (pickup == null)
                {
                    Destroy(replacement);
                    return false;
                }

                _stolenItemId = oldTool.ItemData.ItemId;
                _stolenRuntimeId = Guid.NewGuid().ToString("N");
                pickup.SetPickupRoot(replacement);
                pickup.AssignRuntimeSaveId(_stolenRuntimeId);
                var original = oldTool.PersistenceRoot;
                if (string.IsNullOrEmpty(oldTool.RuntimeSaveId)) PersistentWorldObject.MarkRemoved(original);
                else Destroy(original);
                original.SetActive(false);
                _theftCluePosition = ClueOnCart();
            }

            Physics.SyncTransforms();
            _theftRoomIndex = roomIndex;
            _theftIgnoreRemaining=invitationTimeoutSeconds;_nextSearchCall=Time.time+2;
            _stage = Stage.Theft;
            classroomSmilly?.YieldToMarce();
            _theftBlackout = StartCoroutine(FlashTheftLights());
            EnsureTheftPresentation();
            return true;
        }

        private static Vector3 GroundBelow(Vector3 point, Transform ignored)
        {
            float highest = float.NegativeInfinity;
            foreach (var hit in Physics.RaycastAll(point + Vector3.up, Vector3.down, 4f,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(ignored)) highest = Mathf.Max(highest, hit.point.y);
            if (float.IsFinite(highest)) point.y = highest;
            return point + Vector3.up * 0.05f;
        }

        private Vector3 ClueOnCart()
        {
            if (_theftBin == null) _theftBin = theftCart.GetComponentInChildren<TrashBinInteractable>(true);
            Vector3 center = theftCart.BodyCenter;
            if (_theftBin != null)
                center += Vector3.ProjectOnPlane(center - _theftBin.transform.position, Vector3.up).normalized * 0.23f;
            if (Physics.Raycast(center + Vector3.up * 0.35f, Vector3.down, out var deck, 0.9f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                deck.transform.IsChildOf(theftCart.transform))
                return deck.point + Vector3.up * 0.02f;
            return center + Vector3.up * 0.08f;
        }

        private Quaternion ClueCartYaw => Quaternion.Euler(0f, theftCart.transform.eulerAngles.y, 0f);

        private IEnumerator FlashTheftLights()
        {
            _theftSwitches.AddRange(theftFloor.GetComponentsInChildren<LightSwitchInteract>(true));
            foreach (var light in theftFloor.GetComponentsInChildren<Light>(true))
            {
                if (_theftSwitches.Exists(lightSwitch => lightSwitch.ControlsLight(light))) continue;
                _uncontrolledTheftLights.Add(light, light.enabled);
                light.enabled = false;
            }
            foreach (var lightSwitch in _theftSwitches) lightSwitch.SetTemporaryPowerCut(true);

            yield return new WaitForSeconds(TheftBlackoutSeconds);
            RestoreTheftLights();
            _theftBlackout = null;
            if (!BlackoutStarted)
                _dialogue = PlayerDialogueUI.ShowThought(GameLocalization.Pair(
                    "Vừa rồi là gì vậy? Đèn tắt mất một lúc.",
                    "What was that? The lights went out for a moment."));
        }

        private void LateUpdate()
        {
            UpdateConversationLook();
            foreach (var light in _uncontrolledTheftLights.Keys)
                if (light != null) light.enabled = false;
        }

        private void RestoreTheftLights()
        {
            foreach (var lightSwitch in _theftSwitches)
                if (lightSwitch != null) lightSwitch.SetTemporaryPowerCut(false);
            foreach (var entry in _uncontrolledTheftLights)
                if (entry.Key != null) entry.Key.enabled = entry.Value;
            _theftSwitches.Clear();
            _uncontrolledTheftLights.Clear();
        }

        private void EnsureTheftPresentation()
        {
            var room = CurrentTheftRoom;
            foreach (var door in room.doors) door.MarceAccess = true;
            if (CartStolen) theftCart.PrioritizePushing = true;
            if (!_theftPlayed && _marce == null)
            {
                _marcePosition = room.marcePosition;
                Vector3 facing = Vector3.ProjectOnPlane(room.doors[0].ThresholdCenter - _marcePosition, Vector3.up);
                _marceYaw = Quaternion.LookRotation(facing).eulerAngles.y;
                SpawnMarce(rageMarce, false, playGreeting: false);
            }

            if (!_theftClueFound && _theftClue == null) SpawnTheftClue();
        }

        private void SpawnTheftClue()
        {
            _theftClue = new GameObject("Humbie - Missing Equipment") { layer = LayerMask.NameToLayer("Interactable") };
            _theftClue.transform.SetParent(transform, worldPositionStays: true);
            _theftClue.transform.SetPositionAndRotation(_theftCluePosition, Quaternion.identity);
            var visual = Instantiate(deskBear, _theftCluePosition, Quaternion.Euler(90f, 0f, 0f), _theftClue.transform);
            foreach (var body in visual.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            }
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            visual.SetActive(true);

            Bounds bounds = new Bounds(_theftCluePosition, Vector3.one * 0.15f);
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(renderer.bounds);
            Vector3 center = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            visual.transform.position += _theftCluePosition - center;
            var hitbox = _theftClue.AddComponent<BoxCollider>();
            hitbox.isTrigger = true;
            hitbox.center = Vector3.up * (bounds.size.y * 0.5f);
            hitbox.size = bounds.size + Vector3.one * 0.15f;
            if (!CartStolen) _theftClue.transform.rotation = ClueCartYaw;
        }

        private void UpdateTheft()
        {
            var inventory = InventorySystem.Instance;
            if (inventory == null) return;
            EnsureTheftPresentation();
            if(!_theftPlayed&&_marce&&searchCallSfx&&Time.time>=_nextSearchCall&&_conversation==null)
            {
                if(spawnAudio==null||!spawnAudio.isPlaying){PlayMarceSound(searchCallSfx);_nextSearchCall=Time.time+searchCallInterval;}
            }
            if (!CartStolen && _theftClue != null)
            {
                _theftCluePosition = ClueOnCart();
                _theftClue.transform.SetPositionAndRotation(_theftCluePosition, ClueCartYaw);
            }
            SetMissingToolsObjective(_theftClueFound);
            if (_theftBlackout != null || _conversation != null) return;

            var room = CurrentTheftRoom;
            Vector3 playerPosition = inventory.transform.position;
            bool inRoom = room.Contains(playerPosition);
            if (_marce != null)
            {
                foreach (var door in room.doors)
                    if ((door.IsOpen || door.IsOpening) && (_theftEntryDoor == null ||
                        (door.ThresholdCenter - playerPosition).sqrMagnitude <
                        (_theftEntryDoor.ThresholdCenter - playerPosition).sqrMagnitude))
                        _theftEntryDoor = door;

                if (_theftEntryDoor != null || inRoom)
                {
                    Vector3 focus = inRoom ? playerPosition : _theftEntryDoor.ThresholdCenter;
                    Vector3 facing = Vector3.ProjectOnPlane(focus - _marce.transform.position, Vector3.up);
                    if (facing.sqrMagnitude > 0.01f)
                        _marce.transform.rotation = Quaternion.RotateTowards(_marce.transform.rotation,
                            Quaternion.LookRotation(facing), 540f * Time.deltaTime);
                }

                if (!_theftQuestionAsked && inRoom && Near(inventory.transform, _marce.transform.position, 4f) &&
                    (_dialogue == null || !_dialogue.IsPlaying))
                {
                    _theftQuestionAsked = true;
                    _theftPromptAfter = Time.time;
                    _theftIgnoreRemaining=invitationTimeoutSeconds;
                }
                if(_theftQuestionAsked&&!_theftPlayed)
                {
                    _theftIgnoreRemaining-=Time.deltaTime;
                    if(_theftIgnoreRemaining<=0)
                    {_theftPlayed=true;RecordRejection(true);_conversation=StartCoroutine(DismissIgnoredTheft());}
                }
            }

            if (!inRoom && HasCarriedEquipmentOut(inventory, room)) FinishTheft(inventory.transform);
        }

        private bool HasCarriedEquipmentOut(InventorySystem inventory, TheftRoom room)
        {
            if (CartStolen) return !room.Contains(theftCart.BodyCenter);
            foreach (var slot in _theftSlots ??= theftCart.GetComponentsInChildren<CartToolSlot>(true))
                if (slot.Item != null && slot.Item.ItemId == _stolenItemId)
                    return inventory.ContainsItem(slot.Item);

            return false;
        }

        private string TheftPrompt
        {
            get
            {
                var inventory = InventorySystem.Instance;
                if (inventory == null || _theftBlackout != null || _conversation != null ||
                    (_dialogue != null && _dialogue.IsPlaying) ||
                    !isActiveAndEnabled || shift.CurrentPhase != ShiftPhase.IN_PROGRESS ||
                    (bootstrapper != null && !bootstrapper.IsGameplayActive)) return string.Empty;
                if (CanPlayAtTheft(inventory))
                    return GameLocalization.Pair("Giữ [E] để nói chuyện với Marce", "Hold [E] to talk to Marce");
                return _theftClue != null && Near(inventory.transform, _theftCluePosition, 4f)
                    ? GameLocalization.Pair("[E] Nhặt Humbie", "[E] Pick up Humbie") : string.Empty;
            }
        }

        private static bool Near(Transform player, Vector3 point, float distance) =>
            Vector3.ProjectOnPlane(player.position - point, Vector3.up).sqrMagnitude <= distance * distance &&
            Mathf.Abs(player.position.y - point.y) < 3f;

        private bool CanPlayAtTheft(InventorySystem inventory) => !_theftPlayed && _theftQuestionAsked &&
            Time.time >= _theftPromptAfter && _marce != null && CurrentTheftRoom.Contains(inventory.transform.position) &&
            Near(inventory.transform, _marce.transform.position, 4f);

        private void InteractWithTheft(GameObject interactor)
        {
            if (interactor == null || string.IsNullOrEmpty(TheftPrompt) ||
                !interactor.TryGetComponent<InventorySystem>(out var inventory)) return;
            if (CanPlayAtTheft(inventory))
            {
                _conversation=StartCoroutine(InvitationDialogue(inventory,true));
                return;
            }

            _theftClueFound = true;
            RemoveTheftClue();
            SetMissingToolsObjective(true);
            _dialogue = PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Đây là Humbie của Marce à? Sao nó lại ở đây?",
                    "Is this Marce's teddy bear? Why is it here?"),
                MissingEquipmentLine());
        }

        private string MissingEquipmentLine()
        {
            if (CartStolen) return GameLocalization.Pair("Xe đẩy của mình đâu rồi?", "Where's my cart?");
            return _stolenItemId.IndexOf("mop", StringComparison.OrdinalIgnoreCase) >= 0
                ? GameLocalization.Pair("Cây lau nhà của mình đâu rồi?", "Where's my mop?")
                : GameLocalization.Pair("Cây chổi của mình đâu rồi?", "Where's my broom?");
        }
        private void AcceptTheftInvitation()
        {
            _theftPlayed=true;
            if(Run is RunSaveData run&&run.marceReconciliations<MaxReconciliations)
            {
                run.marceReconciliations++;run.marceDeclinedVisits=0;run.marceMissedVisits=0;run.marceRefusalsThatDay=0;run.marceRageUnlocked=false;run.marceTheftTriggered=false;
            }
        }
        private IEnumerator DismissIgnoredTheft()
        {
            if(_marce)NightShiftJanitor.Utilities.ModelFadeOut.Hide(_marce,.6f);
            yield return new WaitForSeconds(.65f);RemoveMarce();_conversation=null;
        }

        private void FinishTheft(Transform player)
        {
            var doors = CurrentTheftRoom.doors;
            theftCart.PrioritizePushing = false;
            if (!_theftPlayed) SayIgnored();
            RemoveMarce();
            RemoveTheftClue();
            SetMissingToolsObjective(false);
            foreach (var door in doors)
            {
                door.MarceAccess = false;
                if (!door.IsOpen && !door.IsOpening) continue;
                float clearance = door.LeafWidth * 2f + 1f;
                StartCoroutine(door.SwingBoth(false, 0.65f, () =>
                    !Near(player, door.ThresholdCenter, clearance) &&
                    !Near(theftCart.transform, door.ThresholdCenter, clearance)));
            }
            ClearTheftState();
            ScheduleNextVisit();
        }

        private void SetMissingToolsObjective(bool visible)
        {
            if (_theftHud == null && visible) _theftHud = FindAnyObjectByType<MissionHUD>(FindObjectsInactive.Include);
            if (_theftHud != null) _theftHud.SetMissingToolsObjective(visible);
        }

        private void RemoveTheftClue()
        {
            if (_theftClue == null) return;
            _theftClue.SetActive(false);
            Destroy(_theftClue);
            _theftClue = null;
        }

        private void HideTheftPresentation()
        {
            if (_theftBlackout != null) StopCoroutine(_theftBlackout);
            _theftBlackout = null;
            RestoreTheftLights();
            RemoveTheftClue();
            SetMissingToolsObjective(false);
            if (theftCart != null) theftCart.PrioritizePushing = false;
            if (_stage != Stage.Theft || !HasTheftLayout) return;
            foreach (var door in CurrentTheftRoom.doors) door.MarceAccess = false;
        }

        private void ClearTheftState()
        {
            _theftRoomIndex = 0;
            _stolenItemId = null;
            _stolenRuntimeId = null;
            _theftCluePosition = Vector3.zero;
            _theftClueFound = false;
            _theftQuestionAsked = false;
            _theftPlayed = false;
            _theftIgnoreRemaining=invitationTimeoutSeconds;_nextSearchCall=0;
            _theftPromptAfter = 0f;
            _theftEntryDoor = null;
        }

        internal bool CanRestoreTheftLayout(MarceGameSaveData data) => data.classroomStage != (int)Stage.Theft ||
            (HasTheftLayout && data.theftRoomIndex < theftRooms.Length);

        private static bool IsValidTheftSave(MarceGameSaveData data) => data.theftRoomIndex >= 0 &&
            !string.IsNullOrEmpty(data.stolenItemId) &&
            (data.stolenItemId == StolenCartId || !string.IsNullOrEmpty(data.stolenRuntimeId)) &&
            (!data.theftPlayed || data.theftQuestionAsked) &&
            float.IsFinite(data.theftCluePosition.x) && float.IsFinite(data.theftCluePosition.y) &&
            float.IsFinite(data.theftCluePosition.z);

        private void RestoreTheftState(MarceGameSaveData data)
        {
            _theftRoomIndex = data.theftRoomIndex;
            _stolenItemId = data.stolenItemId;
            _stolenRuntimeId = data.stolenRuntimeId;
            _theftCluePosition = data.theftCluePosition;
            _theftClueFound = data.theftClueFound;
            _theftQuestionAsked = data.theftQuestionAsked;
            _theftPlayed = data.theftPlayed;
            _theftIgnoreRemaining=data.theftInvitationRemaining>0?data.theftInvitationRemaining:invitationTimeoutSeconds;_nextSearchCall=Time.time+2;
        }
    }
}
