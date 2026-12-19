using UnityEditor;
using UnityEngine;

public static class Zone1BuildAll
{
    [MenuItem("Tools/Nicholas/Zone 1/Build Everything")]
    public static void Run()
    {
        Zone1RendererSetup.Run();
        Debug.Log("[Zone1] " + Zone1KitBuilder.BuildKit());
        BloodAssetBuilder.Run();
        Debug.Log("[Zone1] " + Zone1CivilianBuilder.Run());
        Debug.Log("[Zone1] " + Zone1VehicleBuilder.Run());
        Zone1MapBuilder.BuildScenes();
        DistantCellBuilder.BuildAll();
        Zone1AddressablesSetup.Run();
        Debug.Log("[Zone1] BUILD EVERYTHING DONE");
    }
}
