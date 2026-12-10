using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.UI
{
    public sealed partial class PlayerDialogueUI
    {
        private int _interactionDepth,_focusedChoice;
        private readonly List<(CanvasGroup Group,float Alpha,bool Interactable,bool Blocks,bool Added)> _hiddenHotbars=new();
        private GameObject _choicesRoot;
        private Button[] _choiceButtons;
        private Outline[] _choiceBorders;
        private Action<int> _choiceResult;
        private TextMeshProUGUI _npcWarning;
        private float _warningUntil;
        // Sources of the open choices and of the warning (plain text or Bilingual), re-resolved on a language switch.
        private string[] _choiceSources;
        private TextMeshProUGUI[] _choiceTexts;
        private string _warningSource;
        public bool IsChoosing => _choiceResult!=null;
        public int ChoiceCount => IsChoosing?_choiceButtons.Length:0;
        public static PlayerDialogueUI Current => _gameplayDialogue;
        public static bool IsInteractionActive => _gameplayDialogue && (_gameplayDialogue._interactionDepth > 0 || _gameplayDialogue.IsChoosing);

        public static IDisposable BeginInteraction()
        {
            var ui=EnsureDialogue();ui.AcquireHud();return new InteractionLease(ui);
        }
        private sealed class InteractionLease:IDisposable
        {
            private PlayerDialogueUI ui;
            public InteractionLease(PlayerDialogueUI value){ui=value;}
            public void Dispose(){if(ui)ui.ReleaseHud();ui=null;}
        }
        private static PlayerDialogueUI EnsureDialogue()
        {if(!_gameplayDialogue)new GameObject("Player Dialogue").AddComponent<PlayerDialogueUI>();return _gameplayDialogue;}
        private void AcquireHud()
        {
            if(_interactionDepth++>0)return;
            HudVisibility.Hide(this);
            NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this,true);
            NightShiftJanitor.Core.SceneLookup.Find<PlayerInteraction>()?.CancelCurrentInteraction();
            foreach(var hotbar in FindObjectsByType<HotbarUI>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if(!hotbar.gameObject.activeInHierarchy)continue;
                var group=hotbar.GetComponent<CanvasGroup>();bool added=!group;if(!group)group=hotbar.gameObject.AddComponent<CanvasGroup>();
                _hiddenHotbars.Add((group,group.alpha,group.interactable,group.blocksRaycasts,added));
                group.alpha=0;group.interactable=false;group.blocksRaycasts=false;
            }
            if(_frame)_frame.rectTransform.anchoredPosition=new Vector2(0,64);
        }
        private void ReleaseHud()
        {
            if(_interactionDepth<=0||--_interactionDepth>0)return;
            HudVisibility.Show(this);
            NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this,false);
            foreach(var state in _hiddenHotbars)if(state.Group)
            {state.Group.alpha=state.Alpha;state.Group.interactable=state.Interactable;state.Group.blocksRaycasts=state.Blocks;}
            _hiddenHotbars.Clear();if(_frame)_frame.rectTransform.anchoredPosition=new Vector2(0,220);
        }
        public static PlayerDialogueUI ShowChoices(Action<int> selected,params string[] options)
        {
            if(selected==null)throw new ArgumentNullException(nameof(selected));
            if(options==null||options.Length==0)throw new ArgumentException("Dialogue needs at least one option");
            var ui=EnsureDialogue();ui.Clear();ui.BuildChoices(selected,options);return ui;
        }
        private void BuildChoices(Action<int> selected,string[] options)
        {
            if(!_canvasRect.GetComponent<GraphicRaycaster>())_canvasRect.gameObject.AddComponent<GraphicRaycaster>();
            _choicesRoot=new GameObject("Dialogue response choices",typeof(RectTransform),typeof(Image));
            var rect=(RectTransform)_choicesRoot.transform;rect.SetParent(_canvasRect,false);rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,0);
            rect.anchoredPosition=new Vector2(0,64);rect.sizeDelta=new Vector2(1300,options.Length*86+24);
            _choicesRoot.GetComponent<Image>().color=new Color(.012f,.012f,.015f,.94f);
            _choiceButtons=new Button[options.Length];
            _choiceBorders=new Outline[options.Length];
            _choiceSources=(string[])options.Clone();
            _choiceTexts=new TextMeshProUGUI[options.Length];
            for(int i=0;i<options.Length;i++)
            {
                int index=i;var row=new GameObject("Response "+(i+1),typeof(RectTransform),typeof(Image),typeof(Button));row.transform.SetParent(rect,false);
                var r=(RectTransform)row.transform;r.anchorMin=new Vector2(0,1);r.anchorMax=new Vector2(1,1);r.pivot=new Vector2(.5f,1);r.offsetMin=new Vector2(12,-12-i*86-76);r.offsetMax=new Vector2(-12,-12-i*86);
                var image=row.GetComponent<Image>();image.color=new Color(.035f,.035f,.045f,1);
                var button=row.GetComponent<Button>();button.targetGraphic=image;button.navigation=new Navigation{mode=Navigation.Mode.None};
                button.transition=Selectable.Transition.None;
                var border=row.AddComponent<Outline>();border.effectColor=Color.white;border.effectDistance=new Vector2(2,-2);border.useGraphicAlpha=false;border.enabled=false;_choiceBorders[i]=border;
                var events=row.AddComponent<EventTrigger>();
                var hover=new EventTrigger.Entry{eventID=EventTriggerType.PointerEnter};hover.callback.AddListener(_=>FocusChoice(index));events.triggers.Add(hover);
                var focus=new EventTrigger.Entry{eventID=EventTriggerType.Select};focus.callback.AddListener(_=>UpdateChoiceBorder(index));events.triggers.Add(focus);
                button.onClick.AddListener(()=>SelectChoice(index));_choiceButtons[i]=button;
                var label=new GameObject("Response text",typeof(RectTransform),typeof(TextMeshProUGUI));label.transform.SetParent(r,false);
                var lr=(RectTransform)label.transform;lr.anchorMin=Vector2.zero;lr.anchorMax=Vector2.one;lr.offsetMin=new Vector2(24,8);lr.offsetMax=new Vector2(-24,-8);
                var text=label.GetComponent<TextMeshProUGUI>();text.font=_text.font;text.fontSize=34;text.alignment=TextAlignmentOptions.MidlineLeft;text.color=Color.white;text.raycastTarget=false;
                // Long (English) answers shrink to fit their row on up to two lines instead of clipping.
                text.textWrappingMode=TextWrappingModes.Normal;text.enableAutoSizing=true;text.fontSizeMax=34;text.fontSizeMin=20;
                _choiceTexts[i]=text;
            }
            RefreshChoiceTexts();
            _choiceResult=selected;_focusedChoice=0;PlayerInputs.Instance?.SwitchUIActionMap();FocusChoice(0);
        }
        private void RefreshChoiceTexts()
        {
            if(_choiceTexts==null||_choiceSources==null)return;
            for(int i=0;i<_choiceTexts.Length&&i<_choiceSources.Length;i++)
                if(_choiceTexts[i])_choiceTexts[i].text=$"{i+1}. {Resolve(_choiceSources[i])}";
        }
        private void RefreshWarningText()
        {if(_npcWarning&&_warningSource!=null)_npcWarning.text=Resolve(_warningSource);}
        private void FocusChoice(int index)
        {UpdateChoiceBorder((index+_choiceButtons.Length)%_choiceButtons.Length);EventSystem.current?.SetSelectedGameObject(_choiceButtons[_focusedChoice].gameObject);}
        private void UpdateChoiceBorder(int index)
        {_focusedChoice=index;for(int i=0;i<_choiceBorders.Length;i++)_choiceBorders[i].enabled=i==index;}
        public void SelectChoice(int index)
        {
            if(!IsChoosing||index<0||index>=_choiceButtons.Length||Time.timeScale<=0)return;
            var callback=_choiceResult;_choiceResult=null;if(_choicesRoot){_choicesRoot.SetActive(false);Destroy(_choicesRoot);}_choicesRoot=null;RestoreChoiceInput();callback(index);
        }
        private void CancelChoices()
        {
            if(!IsChoosing)return;var callback=_choiceResult;_choiceResult=null;if(_choicesRoot){_choicesRoot.SetActive(false);Destroy(_choicesRoot);}_choicesRoot=null;RestoreChoiceInput();callback(-1);
        }
        private void RestoreChoiceInput()
        {var inputs=PlayerInputs.Instance;var game=NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();if(inputs&&!PlayerInputs.MenuEntryRequested&&Time.timeScale>0&&game?.IsGameplayActive!=false&&game?.IsGameplayPaused!=true&&NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.CurrentPhase!=ShiftPhase.ENDED)inputs.SwitchPlayerActionMap();}
        private void UpdateChoicesAndWarning()
        {
            if(_npcWarning){float remaining=_warningUntil-Time.time;_npcWarning.gameObject.SetActive(remaining>0);_npcWarning.alpha=Mathf.Clamp01(remaining/.8f);}
            if(!IsChoosing||Time.timeScale<=0)return;
            if(Cursor.lockState!=CursorLockMode.None){PlayerInputs.Instance?.SwitchUIActionMap();Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
            var keyboard=Keyboard.current;var pad=Gamepad.current;
            if(keyboard?.downArrowKey.wasPressedThisFrame==true||pad?.dpad.down.wasPressedThisFrame==true)FocusChoice(_focusedChoice+1);
            if(keyboard?.upArrowKey.wasPressedThisFrame==true||pad?.dpad.up.wasPressedThisFrame==true)FocusChoice(_focusedChoice-1);
            if(keyboard?.digit1Key.wasPressedThisFrame==true){SelectChoice(0);return;}
            if(keyboard?.digit2Key.wasPressedThisFrame==true&&_choiceButtons.Length>1){SelectChoice(1);return;}
            if(keyboard?.digit3Key.wasPressedThisFrame==true&&_choiceButtons.Length>2){SelectChoice(2);return;}
            if(keyboard?.enterKey.wasPressedThisFrame==true||keyboard?.eKey.wasPressedThisFrame==true||pad?.buttonSouth.wasPressedThisFrame==true)SelectChoice(_focusedChoice);
        }
        public static void ShowWarning(string message,float seconds=6)
        {
            var ui=EnsureDialogue();
            if(!ui._npcWarning)
            {
                var go=new GameObject("NPC relationship warning",typeof(RectTransform),typeof(TextMeshProUGUI));go.transform.SetParent(ui._canvasRect,false);
                var rect=(RectTransform)go.transform;rect.anchorMin=new Vector2(.08f,1);rect.anchorMax=new Vector2(.92f,1);rect.pivot=new Vector2(.5f,1);rect.anchoredPosition=new Vector2(0,-48);rect.sizeDelta=new Vector2(0,76);
                ui._npcWarning=go.GetComponent<TextMeshProUGUI>();ui._npcWarning.font=ui._text.font;ui._npcWarning.fontSize=36;ui._npcWarning.fontStyle=FontStyles.Bold;ui._npcWarning.alignment=TextAlignmentOptions.Top;
                ui._npcWarning.color=new Color(1,.22f,.22f);ui._npcWarning.raycastTarget=false;
            }
            ui._warningSource=message??string.Empty;ui._npcWarning.text=Resolve(ui._warningSource);ui._warningUntil=Time.time+seconds;ui._npcWarning.gameObject.SetActive(true);
        }
    }
}
