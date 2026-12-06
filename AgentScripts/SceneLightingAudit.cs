using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;
using System.Linq;
using System.Text;

public static class SceneLightingAudit
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var rp = GraphicsSettings.currentRenderPipeline;
        sb.AppendLine($"pipeline={rp} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}");
        if (rp != null)
        {
            var so = new SerializedObject(rp);
            foreach (var n in new[] { "m_MainLightRenderingMode", "m_MainLightShadowsSupported", "m_MainLightShadowmapResolution", "m_AdditionalLightsRenderingMode", "m_AdditionalLightsPerObjectLimit", "m_AdditionalLightShadowsSupported", "m_AdditionalLightShadowmapResolution", "m_ShadowDistance", "m_ShadowCascadeCount", "m_SoftShadowsSupported", "m_HDR", "m_MSAA", "m_RenderScale" })
            {
                var p = so.FindProperty(n);
                if (p != null) sb.AppendLine($"rp.{n}={p.propertyType switch { SerializedPropertyType.Boolean => p.boolValue.ToString(), SerializedPropertyType.Integer => p.intValue.ToString(), SerializedPropertyType.Float => p.floatValue.ToString("F3"), SerializedPropertyType.Enum => p.enumDisplayNames[p.enumValueIndex], _ => p.displayName }}");
            }
        }
        sb.AppendLine($"ambientMode={RenderSettings.ambientMode} sky={RenderSettings.ambientSkyColor} equator={RenderSettings.ambientEquatorColor} ground={RenderSettings.ambientGroundColor} intensity={RenderSettings.ambientIntensity} fog={RenderSettings.fog} fogColor={RenderSettings.fogColor} fogMode={RenderSettings.fogMode} fogDensity={RenderSettings.fogDensity}");
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include).OrderBy(x => x.name))
        {
            sb.AppendLine($"light={l.name} active={l.gameObject.activeInHierarchy} type={l.type} mode={l.lightmapBakeType} intensity={l.intensity} color={l.color} temp={l.useColorTemperature}/{l.colorTemperature} range={l.range} spot={l.spotAngle}/{l.innerSpotAngle} shadows={l.shadows}/{l.shadowStrength} pos={l.transform.position} rot={l.transform.eulerAngles}");
        }
        foreach (var v in Object.FindObjectsByType<Volume>(FindObjectsInactive.Include))
        {
            sb.AppendLine($"volume={v.name} global={v.isGlobal} weight={v.weight} priority={v.priority} profile={(v.sharedProfile != null ? v.sharedProfile.name : "null")} mask={v.gameObject.layer}");
            if (v.sharedProfile == null) continue;
            foreach (var c in v.sharedProfile.components)
            {
                sb.Append($"  {c.GetType().Name} active={c.active}");
                foreach (var p in c.parameters)
                    sb.Append($" {p.GetType().Name}={p}");
                sb.AppendLine();
            }
        }
        var gm = VolumeManager.instance.globalDefaultProfile;
        var qm = VolumeManager.instance.qualityDefaultProfile;
        sb.AppendLine($"defaultGlobal={(gm != null ? gm.name : "null")} defaultQuality={(qm != null ? qm.name : "null")}");
        foreach (var c in gm?.components ?? Enumerable.Empty<VolumeComponent>())
            sb.AppendLine($"  defaultGlobal.{c.GetType().Name} active={c.active} {string.Join(" ", c.parameters.Select(p => p.GetType().Name + "=" + p))}");
        foreach (var c in qm?.components ?? Enumerable.Empty<VolumeComponent>())
            sb.AppendLine($"  defaultQuality.{c.GetType().Name} active={c.active} {string.Join(" ", c.parameters.Select(p => p.GetType().Name + "=" + p))}");
        return sb.ToString();
    }
}