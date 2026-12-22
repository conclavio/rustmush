// Stubs for the `Unity.RenderPipelines.Core.Runtime` assembly.
namespace UnityEngine.Rendering
{
    public class VolumeProfile : ScriptableObject { }
    public class Volume : Behaviour
    {
        public bool isGlobal { get; set; }
        public VolumeProfile sharedProfile { get; set; }
    }
}
