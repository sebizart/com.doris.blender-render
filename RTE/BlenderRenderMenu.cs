using Battlehub;
using Battlehub.RTCommon;
using Battlehub.RTEditor;
using Battlehub.UIControls.MenuControl;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Doris.BlenderRender.RTE
{
    [MenuDefinition]
    public static class BlenderRenderMenu
    {
        public const string WindowType = "BlenderRender";
        public const string Header = "Rendu Blender";

        static IWindowManager s_registeredWith;
        static GameObject s_template;
        static BlenderRenderRegistration s_registration;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void RegisterAssembly()
        {
            KnownAssemblies.Add(typeof(BlenderRenderMenu).Assembly.GetName().Name);
            s_registeredWith = null;
            s_registration = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_registration != null)
                return;
            var go = new GameObject("__BlenderRenderRegistration") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(go);
            s_registration = go.AddComponent<BlenderRenderRegistration>();
            SceneManager.sceneLoaded += (scene, mode) => TryRegister();
        }

        internal static void TryRegister()
        {
            var wm = IOC.Resolve<IWindowManager>();
            if (wm == null || (wm is Object unity && unity == null))
                return;
            if (ReferenceEquals(s_registeredWith, wm) && s_template != null)
                return;
            EnsureRegistered(wm);
        }

        [MenuCommand("MenuWindow/" + Header)]
        public static void Open()
        {
            var wm = IOC.Resolve<IWindowManager>();
            if (wm == null)
            {
                Debug.LogWarning("[BlenderRender] Gestionnaire de fenêtres Battlehub introuvable.");
                return;
            }
            EnsureRegistered(wm);
            wm.CreateWindow(WindowType);
        }

        public static void EnsureRegistered(IWindowManager wm)
        {
            if (ReferenceEquals(s_registeredWith, wm) && s_template != null)
                return;
            wm.RegisterWindow(WindowType, Header, null, Template(), false, 1);
            s_registeredWith = wm;
        }

        static GameObject Template()
        {
            if (s_template != null)
                return s_template;
            var holder = new GameObject("__BlenderRenderTemplates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            s_template = new GameObject("BlenderRenderWindow", typeof(RectTransform), typeof(BlenderRenderPanel));
            s_template.layer = 5;
            s_template.transform.SetParent(holder.transform, false);
            return s_template;
        }
    }

    internal sealed class BlenderRenderRegistration : MonoBehaviour
    {
        IRTEState _state;

        void Awake() => BlenderRenderMenu.TryRegister();

        void Update()
        {
            var state = IOC.Resolve<IRTEState>();
            if (!ReferenceEquals(state, _state))
            {
                if (_state != null)
                    _state.Created -= OnCreated;
                _state = state;
                if (_state != null)
                    _state.Created += OnCreated;
            }
            BlenderRenderMenu.TryRegister();
        }

        void OnCreated(object editor) => BlenderRenderMenu.TryRegister();

        void OnDestroy()
        {
            if (_state != null)
                _state.Created -= OnCreated;
        }
    }
}
