using UnityEditor;
using UnityEngine;
class IslesImport : AssetPostprocessor
{
    const string Root="Assets/Resources/Isles3D/";
    void OnPreprocessModel(){
        if(!assetPath.StartsWith(Root))return;
        var m=(ModelImporter)assetImporter;
        m.animationType=ModelImporterAnimationType.Legacy;
        m.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
        m.importLights=m.importCameras=false;
        m.importBlendShapes=true;
    }
    void OnPreprocessTexture(){
        if(assetPath.StartsWith(Root)&&assetPath.EndsWith("_Normal.png"))
            ((TextureImporter)assetImporter).textureType=TextureImporterType.NormalMap;
    }
    public static void Check(){
        foreach(var id in AssetDatabase.FindAssets("t:Model",new[]{Root.TrimEnd('/')})){
            string path=AssetDatabase.GUIDToAssetPath(id);
            var go=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var clips=AnimationUtility.GetAnimationClips(go);
            Debug.Log("ISLES "+go.name+" "+go.GetComponentsInChildren<Renderer>(true).Length+" "+string.Join(",",System.Array.ConvertAll(clips,c=>c.name)));
        }
    }
}
