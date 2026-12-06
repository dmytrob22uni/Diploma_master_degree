using UnityEngine;
using System.Collections.Generic;
using Coursework_Master_Degree.Items.Part;
using Coursework_Master_Degree.Items.Power;
using Coursework_Master_Degree.Items.Surface;

namespace Coursework_Master_Degree.Game.StateMachine.State.ItemPlace
{
    public class ItemPlaceData
    {
        public GameObject ItemGameObject;
        public Transform MovableTransform;
        public GameState ReturnGameState;
        public bool IsCancelAvailable;
        public bool IsInstallModeAvailable;
        public PartsAssembly InstallTargetAssembly;
        public string InstallBlockReason;
        public string ItemName;
        public GameObject GhostGameObject;
        public List<MeshRenderer> GhostMeshRenderers;
        public List<Transform> GhostCorners;
        public ItemSurfaceDataHolder RequiredSurface;
        public bool IsSurfaceRestricted;

        // Power items can be mounted on walls and ceilings, which are not
        // authored as shelves. They use the hit normal for orientation and do
        // not need an ItemSurfaceDataHolder to confirm placement.
        public bool AllowAnySurface;
        public PowerSurfaceMount SurfaceMount = PowerSurfaceMount.Any;
        public bool UseSurfaceNormalOrientation;
    }
}
