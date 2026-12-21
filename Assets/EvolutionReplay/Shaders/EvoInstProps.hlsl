#ifndef EVO_INST_PROPS_INCLUDED
#define EVO_INST_PROPS_INCLUDED
// Evolution/VertexLit's per-instance values, read the same way whichever path drew the instance:
// - classic GPU instancing: Graphics.RenderMeshInstanced with MaterialPropertyBlock arrays (the UnityInstancing buffers);
// - DOTS instancing: EvoBRG (a BatchRendererGroup) keeps every instance's values in one GraphicsBuffer, and the batch's
//   metadata says where each property's array starts (DOTS_INSTANCING_ON: URP's Core.hlsl reads the object matrices
//   from it too).
// _EvoGrow: how grown a plant is (EvoEmerge). _EvoRecol: an animal's own colour (EvoRecolour). _EvoFlexA/B: an animal's
// spine bend and jaw (EvoFlex).
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    UNITY_DOTS_INSTANCING_START(MaterialPropertyMetadata)
        UNITY_DOTS_INSTANCED_PROP(float, _EvoGrow)
        UNITY_DOTS_INSTANCED_PROP(float4, _EvoRecol)
        UNITY_DOTS_INSTANCED_PROP(float4, _EvoFlexA)
        UNITY_DOTS_INSTANCED_PROP(float4, _EvoFlexB)
    UNITY_DOTS_INSTANCING_END(MaterialPropertyMetadata)
    #define EVO_GROW  UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _EvoGrow)
    #define EVO_RECOL UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _EvoRecol)
    #define EVO_FLEXA UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _EvoFlexA)
    #define EVO_FLEXB UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _EvoFlexB)
#else
    #if defined(_EVO_FOLIAGE)
    UNITY_INSTANCING_BUFFER_START(EvoGrowProps)
        UNITY_DEFINE_INSTANCED_PROP(float, _EvoGrow)
    UNITY_INSTANCING_BUFFER_END(EvoGrowProps)
    #define EVO_GROW UNITY_ACCESS_INSTANCED_PROP(EvoGrowProps, _EvoGrow)
    #endif
    #if defined(_EVO_RECOLOR)
    UNITY_INSTANCING_BUFFER_START(EvoRecolProps)
        UNITY_DEFINE_INSTANCED_PROP(float4, _EvoRecol)
    UNITY_INSTANCING_BUFFER_END(EvoRecolProps)
    #define EVO_RECOL UNITY_ACCESS_INSTANCED_PROP(EvoRecolProps, _EvoRecol)
    #endif
    #if defined(_EVO_FLEX)
    UNITY_INSTANCING_BUFFER_START(EvoFlexProps)
        UNITY_DEFINE_INSTANCED_PROP(float4, _EvoFlexA)
        UNITY_DEFINE_INSTANCED_PROP(float4, _EvoFlexB)
    UNITY_INSTANCING_BUFFER_END(EvoFlexProps)
    #define EVO_FLEXA UNITY_ACCESS_INSTANCED_PROP(EvoFlexProps, _EvoFlexA)
    #define EVO_FLEXB UNITY_ACCESS_INSTANCED_PROP(EvoFlexProps, _EvoFlexB)
    #endif
#endif
#endif
