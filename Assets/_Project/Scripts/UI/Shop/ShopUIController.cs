using UnityEngine;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Scripts.UI;

namespace NightShiftJanitor.UI
{
    public class ShopUIController: MonoBehaviour
    {
        [Header("Shop UI References")]
        [SerializeField] private GameObject shopUI;
        [Tooltip("Object chứa các slot ui")]
        [SerializeField] private Transform slotsHolder;
        [SerializeField] private ShopSlotUI slotUITemplate;
        [SerializeField] private Button btn_close;

        [Header("Detail frame references")]
        [SerializeField] private Image img_itemIconDetailFrame;
        [SerializeField] private TMP_Text txt_itemName;
        [SerializeField] private TMP_Text txt_itemDescription;
        [SerializeField] private TMP_Text txt_itemPrice;
        [SerializeField] private Button btn_buyButton;

        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private TMP_Text shopTitleText;

        // The shopkeeper sits at 75 % of the screen width (half way across the right half), clear of the list.
        private const float KeeperScreenOffset = 0.5f;
        private const float KeeperTurnSeconds = 0.45f;

        private bool _isDetailFrameEnabled;
        private BuyableItemDataSO _selectedItem;
        private ShopStation _currentStation;
        private readonly List<ShopSlotUI> _slots = new();
        private TMP_Text _hint;
        private static Sprite _leftScrim;
        private System.IDisposable _dialogueHud;
        private static readonly Dictionary<GameObject, ShopUIController> Owners = new();
        private bool CanPresent => shopUI != null && (!Owners.TryGetValue(shopUI, out var owner) || owner == null || owner == this);
        private bool OwnsUI => shopUI != null && Owners.TryGetValue(shopUI, out var owner) && owner == this;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOwners() => Owners.Clear();

        public bool IsOpen => shopUI != null && shopUI.activeSelf;

        private void Awake() => ApplyHorrorLayout();

        private void ClaimControls()
        {
            if (Owners.TryGetValue(shopUI, out var previous) && previous != null) previous.ReleaseControls();
            Owners[shopUI] = this;
            btn_close.onClick.AddListener(OnCloseButtonClicked);
            btn_buyButton.onClick.AddListener(OnBuyButtonClicked);
        }

        private void ReleaseControls()
        {
            if (btn_close != null) btn_close.onClick.RemoveListener(OnCloseButtonClicked);
            if (btn_buyButton != null) btn_buyButton.onClick.RemoveListener(OnBuyButtonClicked);
            if (OwnsUI) Owners.Remove(shopUI);
        }
        private void OnEnable()
        {
            GameLocalization.Changed += RefreshLanguage;
            ShopStation.OnShopOpened += HandleOpenUI;
            EconomySystem.OnMoneyChanged += HandleMoneyChanged;
        }

        private void OnDisable()
        {
            _dialogueHud?.Dispose();_dialogueHud=null;
            ReleaseControls();
            HorrorScreens.RestoreGameplayHud(this);
            if (_currentStation != null && ShopStation.Serving == _currentStation) ShopStation.Serving = null;
            GameLocalization.Changed -= RefreshLanguage;
            ShopStation.OnShopOpened -= HandleOpenUI;
            EconomySystem.OnMoneyChanged -= HandleMoneyChanged;
        }
        private void DisplaySlotUI(BuyableItemDataSO[] items)
        {
            foreach (Transform child in slotsHolder)
            {
                Destroy(child.gameObject);
            }
            _slots.Clear();

            foreach (var item in items)
            {
                ShopSlotUI newSlot= Instantiate(slotUITemplate, slotsHolder);
                newSlot.gameObject.SetActive(true);

                //Init slot trong ui
                newSlot.SetUp(item, OnUpdateDetailFrame);
                _slots.Add(newSlot);
            }
        }
        private void OnUpdateDetailFrame(BuyableItemDataSO selectedItem)
        {
            _isDetailFrameEnabled = true;

            _selectedItem = selectedItem;
            foreach (ShopSlotUI slot in _slots) slot.SetSelected(slot.Item == selectedItem);

            img_itemIconDetailFrame.enabled = true;
            img_itemIconDetailFrame.sprite = selectedItem.Icon;

            txt_itemName.enabled = true;
            txt_itemName.text = selectedItem.ItemName;

            txt_itemDescription.enabled = true;
            txt_itemDescription.text = selectedItem.Description;

            txt_itemPrice.enabled = true;
            txt_itemPrice.text = HudStyle.Money(selectedItem.Price);

            btn_buyButton.gameObject.SetActive(true);
            btn_buyButton.interactable = (EconomySystem.Instance.CurrentMoney >=  selectedItem.Price);
        }
        private void RefreshLanguage()
        {
            if (!CanPresent) return;
            RefreshBalance();
            if (IsOpen && _currentStation != null) DisplaySlotUI(_currentStation.ItemForSale);
            if (_isDetailFrameEnabled && _selectedItem != null) OnUpdateDetailFrame(_selectedItem);
        }

        //Adapter Method
        private void HandleMoneyChanged(int currentMoney)
        {
            if (!CanPresent) return;
            OnUpdateBuyButton(currentMoney);
            RefreshBalance();
        }

        //Update buyButton visual everytime player's money changes
        private void OnUpdateBuyButton(int currentMoney)
        {
            btn_buyButton.gameObject.SetActive(_isDetailFrameEnabled);
            btn_buyButton.interactable = _selectedItem != null && currentMoney >= _selectedItem.Price;
        }

        //Method for buybutton onClick event
        private void OnBuyButtonClicked()
        {
            if(_currentStation != null && _selectedItem != null)
            {
                _currentStation.SpawnPurchasedItem(_selectedItem);
            }
        }
        private void HandleOpenUI(ShopStation station)
        {
            if(!CanPresent)return;
            ClaimControls();
            _dialogueHud??=PlayerDialogueUI.BeginInteraction();
            _currentStation = station;

            PlayerInputs.Instance?.SwitchUIActionMap();
            HorrorScreens.HideGameplayHud(this);
            FrameKeeper(station);
            DisplaySlotUI(station.ItemForSale);
            shopUI.SetActive(true);
            ShopStation.Serving = station;   // the shopkeeper turns toward the player
            ResetDetailFrame();
            RefreshBalance();
            if (station.ItemForSale.Length > 0) OnUpdateDetailFrame(station.ItemForSale[0]);
            // Enter buys the shown item, as the footer says.
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(btn_buyButton.gameObject);
        }

        /// <summary>Turns the view so the shopkeeper stands in the right half while the list fills the left.</summary>
        private static void FrameKeeper(ShopStation station)
        {
            PlayerLook look = PlayerLook.Instance;
            Transform view = look != null ? look.PlayerCamera : null;
            Camera camera = view != null && view.TryGetComponent(out Camera own) ? own : Camera.main;
            if (view == null || camera == null) return;
            Vector3 toKeeper = station.KeeperFocusPoint - view.position;
            float halfWidth = Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect) * 0.5f;
            float yaw = Mathf.Atan(KeeperScreenOffset * Mathf.Tan(halfWidth * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
            look.FocusOn(view.position + Quaternion.AngleAxis(-yaw, Vector3.up) * toKeeper, KeeperTurnSeconds, interruptible: false);
        }

        private void RefreshBalance()
        {
            if (shopTitleText != null) shopTitleText.text = GameLocalization.Pair("CỬA HÀNG", "SHOP");
            if (balanceText != null) balanceText.text = GameLocalization.Pair("SỐ DƯ", "BALANCE") + "  " +
                HudStyle.Money(EconomySystem.Instance != null ? EconomySystem.Instance.CurrentMoney : 0);
            SetLabel(btn_buyButton, GameLocalization.Pair("MUA", "BUY"));
            SetLabel(btn_close, GameLocalization.Pair("RỜI ĐI", "LEAVE"));
            if (_hint != null) _hint.text = GameLocalization.Pair("ESC  RỜI ĐI   ·   ENTER  MUA",
                "ESC  LEAVE   ·   ENTER  BUY");
        }

        private static void SetLabel(Button button, string text)
        {
            TMP_Text label = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
            if (label != null) label.text = text;
        }

        private void OnCloseButtonClicked()
        {
            CloseForCancel();
        }

        public void CloseForCancel()
        {
            if (shopUI != null && Owners.TryGetValue(shopUI, out var owner) && owner != null && owner != this)
            { owner.CloseForCancel(); return; }
            PlayerInputs.Instance?.SwitchPlayerActionMap();
            ReleaseControls();
            if (shopUI != null) shopUI.SetActive(false);
            HorrorScreens.RestoreGameplayHud(this);
            _dialogueHud?.Dispose();_dialogueHud=null;
            if (ShopStation.Serving == _currentStation) ShopStation.Serving = null;
            _currentStation = null;
            ResetDetailFrame();
        }
        private void ResetDetailFrame()
        {
            _isDetailFrameEnabled = false;
            _selectedItem = null;
            foreach (ShopSlotUI slot in _slots) slot.SetSelected(false);

            txt_itemDescription.enabled = false;
            txt_itemName.enabled = false;
            txt_itemPrice.enabled = false;
            img_itemIconDetailFrame.enabled = false;
            btn_buyButton.gameObject.SetActive(false);
            btn_buyButton.interactable = false;
        }

        /// <summary>
        /// Restyles the serialized shop canvas like the pause screen: no boxes or borders, a dark scrim fading out
        /// toward the shopkeeper on the right, a title and balance top-left, then the list, the item and the
        /// MUA / RỜI ĐI options with the red ▶ cursor. Buttons and listeners stay as they are.
        /// </summary>
        private void ApplyHorrorLayout()
        {
            if (shopUI == null || !CanPresent) return;
            Transform root = shopUI.transform;
            var panel = root.Find("ContentPanel") as RectTransform;
            if (panel == null || panel.Find("ShopHint") != null) return;

            if (root.Find("BlurryBackground") is RectTransform backdrop && backdrop.TryGetComponent(out Image dim))
            {
                Stretch(backdrop);
                dim.color = new Color32(0, 0, 0, 90);
            }
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = new Vector2(0.62f, 1f);
            panel.offsetMin = panel.offsetMax = Vector2.zero;
            if (panel.TryGetComponent(out Image scrim))
            {
                scrim.sprite = LeftScrim();
                scrim.type = Image.Type.Simple;
                scrim.color = Color.black;
            }

            // Strip every decorative box, border and outline; texts, icons and buttons remain.
            foreach (Image image in panel.GetComponentsInChildren<Image>(true))
                if (image.transform != panel && (image.name.StartsWith("Frame") || image.name == "bg" ||
                    image.name is "Header" or "DetailFrame" or "ItemsFrame" or "BalanceFrame"))
                    image.enabled = false;
            foreach (Outline outline in panel.GetComponentsInChildren<Outline>(true)) outline.enabled = false;
            foreach (TMP_Text text in panel.GetComponentsInChildren<TMP_Text>(true))
            {
                // Localized labels here are rewritten by RefreshBalance in both languages.
                if (text.GetComponent("LocalizeStringEvent") is Behaviour localize) localize.enabled = false;
                text.enableAutoSizing = false;
                text.color = HudStyle.Text;
                HudStyle.Outline(text);
            }

            // Title and balance, where the pause screen shows "TẠM DỪNG" and the day.
            Place(panel.Find("Header") as RectTransform, panel, new Vector2(0f, 0f), new Vector2(1190f, 130f));
            PlaceText(shopTitleText, 60f, TextAlignmentOptions.MidlineLeft, new Vector2(74f, -58f), new Vector2(900f, 80f));
            Transform balanceFrame = panel.Find("BalanceFrame");
            Place(balanceFrame as RectTransform, panel, new Vector2(0f, -130f), new Vector2(1190f, 50f));
            PlaceText(balanceText, 26f, TextAlignmentOptions.MidlineLeft, new Vector2(76f, -6f), new Vector2(900f, 36f));
            if (balanceText != null) balanceText.color = HorrorScreens.MenuDim;
            _hint = balanceFrame != null ? balanceFrame.Find("Navigation")?.GetComponent<TMP_Text>() : null;
            if (_hint != null)
            {
                _hint.transform.SetParent(panel, false);
                _hint.name = "ShopHint";
                PlaceText(_hint, 18f, TextAlignmentOptions.BottomLeft, Vector2.zero, new Vector2(1000f, 30f));
                RectTransform hint = _hint.rectTransform;
                hint.anchorMin = hint.anchorMax = hint.pivot = Vector2.zero;
                hint.anchoredPosition = new Vector2(74f, 50f);
                _hint.color = HorrorScreens.MenuDim;
            }

            // Item rows.
            Place(panel.Find("ItemsFrame") as RectTransform, panel, new Vector2(50f, -230f), new Vector2(860f, 260f));
            if (slotsHolder is RectTransform list)
            {
                Stretch(list);
                if (list.TryGetComponent(out VerticalLayoutGroup rows))
                {
                    rows.spacing = 6f;
                    rows.padding = new RectOffset(0, 0, 0, 0);
                    rows.childAlignment = TextAnchor.UpperLeft;
                }
            }

            // The chosen item, then the two options.
            var detail = panel.Find("DetailFrame") as RectTransform;
            Place(detail, panel, new Vector2(50f, -520f), new Vector2(860f, 420f));
            if (img_itemIconDetailFrame != null)
            {
                img_itemIconDetailFrame.preserveAspect = true;
                Place(img_itemIconDetailFrame.rectTransform, detail, new Vector2(24f, 0f), new Vector2(84f, 84f));
            }
            PlaceText(txt_itemName, 40f, TextAlignmentOptions.TopLeft, new Vector2(130f, 0f), new Vector2(560f, 50f));
            PlaceText(txt_itemPrice, 32f, TextAlignmentOptions.TopRight, new Vector2(690f, -4f), new Vector2(162f, 44f));
            PlaceText(txt_itemDescription, 24f, TextAlignmentOptions.TopLeft, new Vector2(130f, -56f), new Vector2(700f, 100f));
            if (txt_itemDescription != null)
            {
                txt_itemDescription.textWrappingMode = TextWrappingModes.Normal;
                txt_itemDescription.color = HorrorScreens.MenuDim;
            }
            if (btn_close != null) btn_close.transform.SetParent(detail, false);
            Option(btn_buyButton, detail, -180f);
            Option(btn_close, detail, -262f);
        }

        private static void Option(Button button, RectTransform parent, float y)
        {
            if (button == null) return;
            Place((RectTransform)button.transform, parent, new Vector2(130f, y), new Vector2(560f, 70f));
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                Stretch(label.rectTransform);
                label.fontSize = 42f;
                label.fontStyle = FontStyles.Normal;
                label.alignment = TextAlignmentOptions.MidlineLeft;
            }
            HorrorMenuCursor.Attach(button, 30f);
        }

        private static void PlaceText(TMP_Text text, float fontSize, TextAlignmentOptions alignment, Vector2 topLeft, Vector2 box)
        {
            if (text == null) return;
            Place(text.rectTransform, text.rectTransform.parent as RectTransform, topLeft, box);
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
        }

        /// <summary>Anchors <paramref name="rect"/> to the top-left of its parent at a pixel offset and size.</summary>
        private static void Place(RectTransform rect, RectTransform parent, Vector2 topLeft, Vector2 size)
        {
            if (rect == null) return;
            if (parent != null && rect.parent != parent) rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = topLeft;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>Black on the left fading to clear on the right, so the list reads and the shopkeeper stays in view.</summary>
        private static Sprite LeftScrim()
        {
            if (_leftScrim != null) return _leftScrim;
            const int width = 128;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            for (int x = 0; x < width; x++)
            {
                float t = x / (width - 1f);
                float alpha = Mathf.Lerp(0.92f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, t)));
                texture.SetPixel(x, 0, new Color(1f, 1f, 1f, alpha));
            }
            texture.Apply();
            _leftScrim = Sprite.Create(texture, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f));
            _leftScrim.hideFlags = HideFlags.DontSave;
            return _leftScrim;
        }
    }
}
