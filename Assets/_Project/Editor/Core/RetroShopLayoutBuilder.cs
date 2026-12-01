using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using NightShiftJanitor.UI;
using NightShiftJanitor.Scripts.UI;

public static class RetroShopLayoutBuilder
{
    static TMP_FontAsset Font => Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
    static readonly Color Face = new Color32(24, 34, 40, 255);
    static readonly Color Edge = new Color32(124, 143, 146, 255);

    public static void Apply()
    {
        foreach (var shop in Object.FindObjectsByType<ShopUIController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var data = new SerializedObject(shop);
            var canvas = (GameObject)data.FindProperty("shopUI").objectReferenceValue;
            if (canvas == null) continue;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            var panel = canvas.transform.Find("ContentPanel") as RectTransform;
            Stretch(panel, new Vector2(.04f, .08f), new Vector2(.59f, .92f));
            Frame(panel, new Color32(11, 17, 22, 245));
            var shade = canvas.transform.Find("BlurryBackground")?.GetComponent<Image>();
            if (shade != null) { shade.sprite = null; shade.color = new Color(0, 0, 0, .14f); }

            var header = panel.Find("Header") as RectTransform;
            Stretch(header, new Vector2(0, .89f), Vector2.one);
            Frame(header, Face);
            var oldHeader = header.Find("bg");
            if (oldHeader != null) oldHeader.gameObject.SetActive(false);
            var title = header.Find("txt_shoptitle").GetComponent<TMP_Text>();
            Place(title.rectTransform, new Vector2(30, -20), new Vector2(660, 60));
            Type(title, 48);
            data.FindProperty("shopTitleText").objectReferenceValue = title;
            var close = (Button)data.FindProperty("btn_close").objectReferenceValue;
            close.transform.SetParent(header, false);
            var closeRect = (RectTransform)close.transform;
            closeRect.anchorMin = closeRect.anchorMax = new Vector2(1, .5f);
            closeRect.pivot = new Vector2(1, .5f);
            closeRect.anchoredPosition = new Vector2(-18, 0);
            closeRect.sizeDelta = new Vector2(155, 58);
            ButtonStyle(close);

            var list = Child(panel, "ItemsFrame");
            Stretch(list, new Vector2(0, .48f), new Vector2(1, .875f));
            Frame(list, Face);
            var holder = (RectTransform)((Transform)data.FindProperty("slotsHolder").objectReferenceValue);
            holder.SetParent(list, false);
            foreach (var layout in holder.GetComponents<LayoutGroup>()) Object.DestroyImmediate(layout);
            var fitter = holder.GetComponent<ContentSizeFitter>();
            if (fitter != null) Object.DestroyImmediate(fitter);
            holder.anchorMin = new Vector2(0, 1); holder.anchorMax = Vector2.one;
            holder.pivot = new Vector2(.5f, 1);
            holder.anchoredPosition = new Vector2(0, -18); holder.sizeDelta = new Vector2(-36, 320);
            var rows = holder.gameObject.AddComponent<VerticalLayoutGroup>();
            rows.childControlWidth = rows.childControlHeight = true;
            rows.childForceExpandHeight = false; rows.childForceExpandWidth = true; rows.spacing = 10;
            var template = (ShopSlotUI)data.FindProperty("slotUITemplate").objectReferenceValue;
            StyleRow(AssetDatabase.GetAssetPath(template));

            var details = panel.Find("DetailFrame") as RectTransform;
            Stretch(details, new Vector2(0, .14f), new Vector2(1, .46f));
            Frame(details, Face);
            var old = details.Find("bg"); if (old != null) old.gameObject.SetActive(false);
            var icon = (Image)data.FindProperty("img_itemIconDetailFrame").objectReferenceValue;
            Place(icon.rectTransform, new Vector2(22, -24), new Vector2(220, 235));
            icon.preserveAspect = true; icon.color = Color.white;
            var name = (TMP_Text)data.FindProperty("txt_itemName").objectReferenceValue;
            Place(name.rectTransform, new Vector2(275, -24), new Vector2(730, 52)); Type(name, 42);
            var description = (TMP_Text)data.FindProperty("txt_itemDescription").objectReferenceValue;
            Place(description.rectTransform, new Vector2(275, -86), new Vector2(725, 110)); Type(description, 32);
            var price = (TMP_Text)data.FindProperty("txt_itemPrice").objectReferenceValue;
            Place(price.rectTransform, new Vector2(275, -222), new Vector2(400, 52)); Type(price, 38);
            var buy = (Button)data.FindProperty("btn_buyButton").objectReferenceValue;
            Place((RectTransform)buy.transform, new Vector2(730, -218), new Vector2(275, 60)); ButtonStyle(buy);
            var footer = Child(panel, "BalanceFrame");
            Stretch(footer, Vector2.zero, new Vector2(1, .12f)); Frame(footer, Face);
            var balance = Label(footer, "Balance", 38);
            Place(balance.rectTransform, new Vector2(28, -24), new Vector2(650, 50));
            data.FindProperty("balanceText").objectReferenceValue = balance;
            var hint = Label(footer, "Navigation", 30);
            hint.text = "ENTER / ESC";
            Place(hint.rectTransform, new Vector2(740, -30), new Vector2(280, 45));
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    static void StyleRow(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var row = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var slot = row.GetComponentInChildren<ShopSlotUI>(true);
            var data = new SerializedObject(slot);
            var button = row.transform.Find("bg")?.GetComponent<Button>();
            if (button == null) button = row.GetComponent<Button>() ?? row.AddComponent<Button>();
            data.FindProperty("btn_slot").objectReferenceValue = button;
            ((RectTransform)row.transform).sizeDelta = new Vector2(1000, 98);
            var element = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            element.minHeight = element.preferredHeight = 98;
            if (button.transform != row.transform) Stretch((RectTransform)button.transform, Vector2.zero, Vector2.one);
            ButtonStyle(button);
            var icon = (Image)data.FindProperty("img_itemIcon").objectReferenceValue;
            foreach (var unused in icon.GetComponents<MonoBehaviour>())
                if (unused is Button || unused.GetType().Name == "OnScreenButton") Object.DestroyImmediate(unused);
            icon.raycastTarget = false;
            icon.transform.SetParent(button.transform, false);
            foreach (var oldLabel in icon.GetComponentsInChildren<TMP_Text>(true))
                if (oldLabel.name == "ItemName" || oldLabel.name == "ItemPrice") Object.DestroyImmediate(oldLabel.gameObject);
            Place(icon.rectTransform, new Vector2(18, -10), new Vector2(76, 76));
            icon.preserveAspect = true; icon.color = Color.white;
            var name = Label(button.transform, "ItemName", 38);
            Place(name.rectTransform, new Vector2(122, -25), new Vector2(590, 52));
            var price = Label(button.transform, "ItemPrice", 38);
            price.alignment = TextAlignmentOptions.TopRight;
            price.rectTransform.anchorMin = price.rectTransform.anchorMax = Vector2.one;
            price.rectTransform.pivot = Vector2.one;
            price.rectTransform.anchoredPosition = new Vector2(-24, -25);
            price.rectTransform.sizeDelta = new Vector2(250, 52);
            data.FindProperty("itemNameText").objectReferenceValue = name;
            data.FindProperty("priceText").objectReferenceValue = price;
            data.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(row, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(row); }
    }

    public static void ButtonStyle(Button button)
    {
        if (button.targetGraphic is Image image) { image.sprite = null; image.color = Color.white; }
        var colors = button.colors;
        colors.normalColor = new Color32(67, 80, 87, 255);
        colors.highlightedColor = colors.selectedColor = new Color32(111, 127, 133, 255);
        colors.pressedColor = new Color32(39, 48, 55, 255);
        colors.disabledColor = new Color32(34, 42, 47, 255);
        colors.fadeDuration = 0; button.colors = colors;
        foreach (var text in button.GetComponentsInChildren<TMP_Text>(true)) { Type(text, 36); text.alignment = TextAlignmentOptions.Center; }
    }

    public static void Frame(RectTransform rect, Color color)
    {
        var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
        image.sprite = null; image.color = color;
        foreach (var outline in rect.GetComponents<Outline>()) Object.DestroyImmediate(outline);
        EdgeRect(rect, "FrameTop", new Vector2(0, 1), Vector2.one, new Vector2(0, -2), new Vector2(0, 2));
        EdgeRect(rect, "FrameBottom", Vector2.zero, new Vector2(1, 0), new Vector2(0, 2), new Vector2(0, 2));
        EdgeRect(rect, "FrameLeft", Vector2.zero, new Vector2(0, 1), new Vector2(2, 0), new Vector2(2, 0));
        EdgeRect(rect, "FrameRight", new Vector2(1, 0), Vector2.one, new Vector2(-2, 0), new Vector2(2, 0));
    }
    static void EdgeRect(Transform parent, string name, Vector2 min, Vector2 max, Vector2 position, Vector2 size)
    {
        var rect = Child(parent, name); rect.anchorMin = min; rect.anchorMax = max;
        rect.anchoredPosition = position; rect.sizeDelta = size;
        var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
        image.color = Edge; image.raycastTarget = false;
    }
    static RectTransform Child(Transform parent, string name)
    {
        var child = parent.Find(name) as RectTransform;
        if (child == null) { child = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); child.SetParent(parent, false); }
        return child;
    }
    static TextMeshProUGUI Label(Transform parent, string name, float size)
    {
        var rect = Child(parent, name);
        var text = rect.GetComponent<TextMeshProUGUI>() ?? rect.gameObject.AddComponent<TextMeshProUGUI>();
        Type(text, size); return text;
    }
    static void Type(TMP_Text text, float size)
    {
        text.font = Font; text.fontSharedMaterial = Font.material; text.color = Color.white;
        text.fontSize = size; text.enableAutoSizing = false; text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.TopLeft; text.margin = Vector4.zero;
    }
    static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    { rect.anchorMin = min; rect.anchorMax = max; rect.pivot = new Vector2(.5f, .5f); rect.offsetMin = rect.offsetMax = Vector2.zero; }
    static void Place(RectTransform rect, Vector2 position, Vector2 size)
    { rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1); rect.anchoredPosition = position; rect.sizeDelta = size; }
}
