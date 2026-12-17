using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering.HighDefinition;
using System.IO;
using System.Linq;
using SmileWater.EditorTools;
[InitializeOnLoad]
static class WaterInspection17
{
    static string path=Path.Combine(Path.GetTempPath(),"Blue18");
    static WaterInspection17()
    {
        if(!AssetDatabase.IsAssetImportWorkerProcess()) EditorApplication.update+=Poll;
    }
    static double next;
    static void Poll()
    {
        if(EditorApplication.timeSinceStartup<next || EditorApplication.isUpdating || EditorApplication.isCompiling) return;
        next=EditorApplication.timeSinceStartup+2;
        if(File.Exists(path+".go") && !Application.isPlaying) EditorApplication.delayCall+=Run;
    }
    static void Log(string s)=>File.AppendAllText(path+".log",s+"\n");
    static void Run()
    {
        if (!File.Exists(path+".go")) return;
        var scene=EditorSceneManager.GetActiveScene();
        Log(scene.path+" dirty="+scene.isDirty+" play="+Application.isPlaying);
        if(scene.path!="Assets/SmileMap/SmileMap.unity" || Application.isPlaying) return;
        string mode=File.ReadAllText(path+".go").Trim();
        File.Delete(path+".go");
        try
        {
            if(mode=="build" || mode=="retry")
            {
                if(scene.isDirty && mode!="retry") {Log("Dirty scene, save skipped");return;}
                SmileWatershed.Rebuild();
                Log("Built");
                if(!EditorSceneManager.SaveScene(scene)) throw new System.Exception("Save failed");
                Log("Saved");
            }
            foreach(var w in Object.FindObjectsByType<WaterSurface>())
                Log(w.name+" "+w.surfaceType+" "+w.GetComponent<MeshRenderer>().enabled+" "+w.GetComponent<MeshFilter>().sharedMesh.vertexCount);
            foreach(string n in new[]{"Smile/Water/Cascade","FullScreen/SmileUnderwater"})
            {
                var sh=Shader.Find(n);
                if(sh)foreach(var m in ShaderUtil.GetShaderMessages(sh)) Log(n+" "+m.message);
            }
            EditorApplication.delayCall+=Shots;
        }
        catch(System.Exception e){Log(e.ToString());}
    }
    static void Shots()
    {
        var g=new GameObject("Water QA"){hideFlags=HideFlags.HideAndDontSave};
        var cam=g.AddComponent<Camera>();
        cam.CopyFrom(Camera.main);
        cam.enabled=false;
        var hd=g.AddComponent<HDAdditionalCameraData>();
        if(Camera.main.TryGetComponent<HDAdditionalCameraData>(out var main)) EditorUtility.CopySerialized(main,hd);
        hd.allowDynamicResolution=false;
        cam.allowDynamicResolution=false;
        cam.fieldOfView=58;
        cam.aspect=1.77778f;
        var rt=new RenderTexture(960,540,24,RenderTextureFormat.ARGB32);
        var original=RenderTexture.active;
        var tex=new Texture2D(960,540,TextureFormat.RGB24,false);
        try
        {
            cam.targetTexture=rt;
            void Shot(string name,Vector3 p,Vector3 target)
            {
                g.transform.position=p;
                g.transform.LookAt(target);
                cam.Render();cam.Render();
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,960,540),0,0);
                tex.Apply();
                File.WriteAllBytes(path+name+".png",tex.EncodeToPNG());
                RenderTexture.active=original;
                Log(name);
            }
            Shot("Lake",new Vector3(2048,44,2048),new Vector3(1980,32,2110));
            Shot("River",new Vector3(2270,64,1940),new Vector3(2222,39,1960));
            Shot("Falls",new Vector3(766,112,2969),new Vector3(723,115,2961));
            Shot("Falls2",new Vector3(1308,68,2712),new Vector3(1276,72,2735));
            Shot("West",new Vector3(1480,-79,1590),new Vector3(1460,-75,1580));
            Shot("Dive",new Vector3(2048,35,2048),new Vector3(2066,39,2048));
            Log("Caustics "+Shader.GetGlobalFloat("_SmileCausticsOn")+" pass "+SmileWater.SmileWaterUnderwaterPass.DebugExecCount);
            Shot("Walk",new Vector3(2037,51,2080),new Vector3(2041,40,2089));
            Shot("Up",new Vector3(1859,65,2150),new Vector3(1891,40,2154));
            Log("Done");
        }
        catch(System.Exception e){Log(e.ToString());}
        finally{cam.targetTexture=null;RenderTexture.active=original;Object.DestroyImmediate(g);Object.DestroyImmediate(tex);Object.DestroyImmediate(rt);}
    }
}
