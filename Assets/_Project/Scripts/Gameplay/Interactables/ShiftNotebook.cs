using UnityEngine;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay
{
    public class ShiftNotebook : MonoBehaviour, IInteractable 
    {
        [SerializeField] private MissionPreview missionPreview;
        [SerializeField] private string _interactPrompt;
        public string InteractionPrompt => NightShiftJanitor.Localization.GameLocalization.Text(_interactPrompt == "" ? "[E] để tương tác" : _interactPrompt);

        [SerializeField] private float _holdDuration = 0.5f;
        public float HoldDuration => _holdDuration;

        public Vector3 FocusPoint
        {
            get
            {
                var renderers=GetComponentsInChildren<Renderer>(true);
                if(renderers.Length==0)return transform.position;
                Bounds bounds=renderers[0].bounds;
                for(int i=1;i<renderers.Length;i++)bounds.Encapsulate(renderers[i].bounds);
                return bounds.center;
            }
        }
        private void Awake()
        {
            // Moving the visible note must not leave its interaction volume at the old spot.
            if(TryGetComponent(out BoxCollider box))box.center=transform.InverseTransformPoint(FocusPoint);
        }
        public void Interact(GameObject interactor)
        {
            if (missionPreview == null)
            {
                Debug.LogWarning("ShiftNotebook is missing MissionPreview.", this);
                return;
            }

            NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.NotebookOpen, ignorePause: true);
            // Handing in the shift goes straight to the end-of-shift note.
            if (missionPreview.TryEndShiftFromNotebook()) return;
            missionPreview.Open();
        }
    }
}
