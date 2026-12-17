using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using SmileMap;

namespace SmileWater.EditorTools
{
    public static class SmileWatershed
    {
        const string Root = "Assets/SmileWater/";
        const string Generated = "Cascade - rebuilt";
        static readonly Dictionary<Material, Material> wet = new Dictionary<Material, Material>();

        // Assets are updated in place so rebuilding keeps every reference stable.
        static T Store<T>(T value, string path) where T : Object
        {
            var old = AssetDatabase.LoadAssetAtPath<T>(Root + path);
            if (!old) { AssetDatabase.CreateAsset(value, Root + path); return value; }
            EditorUtility.CopySerialized(value, old);
            Object.DestroyImmediate(value);
            EditorUtility.SetDirty(old);
            return old;
        }

        static Mesh Surface(string id, Vector3[] v, Vector2[] uv, int[] indices)
        {
            var m = new Mesh { name = id, indexFormat = v.Length > 65534 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.vertices = v;
            m.uv = uv;
            m.triangles = indices;
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return Store(m, "Meshes/" + id + ".asset");
        }

        static int[] Grid(int nx, int ny)
        {
            var index = new int[nx*ny*6];
            int k = 0;
            for (int y=0; y<ny; y++)
            for (int x=0; x<nx; x++)
            {
                int a = y*(nx+1)+x, b = a+nx+1;
                index[k++]=a; index[k++]=b; index[k++]=a+1;
                index[k++]=a+1; index[k++]=b; index[k++]=b+1;
            }
            return index;
        }

        static Mesh Lake()
        {
            var coast = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/SmileMap/Meshes/Lake.asset").vertices;
            int width = coast.Length-1;
            const int rings = 100;
            var v = new Vector3[width*rings+1];
            var uv = new Vector2[v.Length];
            var tris = new List<int>();
            uv[0] = Vector2.one*0.5f;
            for(int j=0;j<rings;j++)
            for(int i=0;i<width;i++)
            {
                int n=1+j*width+i;
                v[n] = Vector3.Lerp(coast[0],coast[i+1],(j+1f)/rings);
                uv[n] = new Vector2(v[n].x,v[n].z)/400f + Vector2.one*0.5f;
                if(i==0) continue;
                int a=j==0?0:n-1-width;
                tris.Add(a); tris.Add(n); tris.Add(n-1);
                if (j==0) continue;
                tris.Add(a); tris.Add(a+1); tris.Add(n);
            }
            return Surface("BlueLake",v,uv,tris.ToArray());
        }

        // Preserve the actual shoreline, branch cuts and canal junction. Split shared
        // edges once so adjacent triangles see identical wave displacement.
        static Mesh River(bool up, Transform river, Transform falls, InstancedRockField rocks)
        {
            string src=up?"RiverCave/River_Upstream_Cut":"River_Downstream_CanalBlend";
            var original=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/SmileMap/Meshes/"+src+".asset");
            var v=new List<Vector3>(original.vertices);
            var uv=new List<Vector2>(original.uv);
            var tris=new List<int>();
            var indices=original.triangles;
            if(up)
            {
                int count=0;
                for(int i=0;i<v.Count-5;i+=2)
                {
                    if(v[i].y-v[i+2].y < 6f || v[i+2].y-v[i+4].y < 6f) continue;
                    var parent=falls.Find(count==0?"Waterfall_1 (32 m)":"Waterfall_2 (26 m)");
                    BuildFall(parent,river.TransformPoint(v[i]),river.TransformPoint(v[i+1]),
                        river.TransformPoint(v[i+4]),river.TransformPoint(v[i+5]),rocks,++count);
                }
                if(count!=2) throw new System.InvalidOperationException("Unexpected river drops");
            }
            for(int k=0;k<indices.Length;k+=3)
            {
                int a=indices[k],b=indices[k+1],c=indices[k+2];
                if(up && Mathf.Max(v[a].y,v[b].y,v[c].y)-Mathf.Min(v[a].y,v[b].y,v[c].y)>6f) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            for (int pass=0;pass<3;pass++)
            {
                var mid=new Dictionary<(int,int),int>();
                int Half(int a,int b)
                {
                    var key=a<b?(a,b):(b,a);
                    if(mid.TryGetValue(key,out int ix)) return ix;
                    mid[key]=v.Count;
                    v.Add((v[a]+v[b])*0.5f);
                    uv.Add((uv[a]+uv[b])*0.5f);
                    return v.Count-1;
                }
                var next=new List<int>(tris.Count*4);
                for(int k=0;k<tris.Count;k+=3)
                {
                    int a=tris[k],b=tris[k+1],c=tris[k+2],x=Half(a,b),y=Half(b,c),z=Half(c,a);
                    next.AddRange(new[]{a,x,z,x,b,y,z,y,c,x,y,z});
                }
                tris=next;
            }
            return Surface(up?"BlueHeadwaters":"BlueOutflow",v.ToArray(),uv.ToArray(),tris.ToArray());
        }

        static GameObject Child(Transform p,string label)
        {
            var g=new GameObject(label);
            g.transform.SetParent(p,false);
            return g;
        }

        static void BuildFall(Transform parent,Vector3 l,Vector3 r,Vector3 bl,Vector3 br,InstancedRockField field,int id)
        {
            var old=parent.Find(Generated);
            if(old) Object.DestroyImmediate(old.gameObject);
            foreach(Transform child in parent)
            {
                // Keep the original splash and drifting mist emitters at the basin.
                if (child.name.StartsWith("ExtraFoam_") || child.name.StartsWith("Ram_Trial_Waterfall_Top") ||
                    child.name.Contains("waterfall_wide") || child.name.Contains("waterfall_dripping"))
                    child.gameObject.SetActive(false);
            }
            var root=Child(parent,Generated).transform;
            Vector3 across=(r-l).normalized;
            Vector3 flow=Vector3.Cross(Vector3.up,across).normalized;
            float drop=l.y-bl.y;
            float duration=Mathf.Sqrt(2*drop/9.81f);
            var shader=Shader.Find("Smile/Water/Cascade");
            for(int layer=0;layer<3;layer++)
            {
                bool pool=layer==2;
                int nx=128, ny=pool?24:60;
                var v=new Vector3[(nx+1)*(ny+1)];
                var uv=new Vector2[v.Length];
                for(int y=0;y<=ny;y++)
                for(int x=0;x<=nx;x++)
                {
                    float u=x/(float)nx,t=y/(float)ny;
                    float lane=Mathf.PerlinNoise(u*14+id*13,layer+0.4f);
                    var lip=Vector3.Lerp(l,r,u);
                    var toe=Vector3.Lerp(bl,br,u);
                    float flight=t*duration;
                    float reach=Vector3.Dot(toe-lip,flow)+3.6f+layer*2.6f+lane*3.1f;
                    Vector3 pos=lip + flow*(reach*t-0.65f) + Vector3.down*(4.905f*flight*flight+t*0.74f);
                    pos+=across*(lane-0.5f)*t*1.25f;
                    if(pool) pos=toe + flow*(t*17f+2.6f) + Vector3.up*(0.14f+lane*0.06f-0.28f*t);
                    int n=y*(nx+1)+x;
                    v[n]=root.InverseTransformPoint(pos);
                    uv[n]=new Vector2(u,t);
                }
                string label="Cascade"+id+"_"+layer;
                var sheet=Child(root,label);
                sheet.AddComponent<MeshFilter>().sharedMesh=Surface(label,v,uv,Grid(nx,ny));
                var mr=sheet.AddComponent<MeshRenderer>();
                mr.shadowCastingMode=ShadowCastingMode.Off;
                var mat=new Material(shader){name=label};
                mat.SetFloat("_Impact",pool?1:0);
                mat.SetFloat("_Density",layer==1?0.51f:0.9f);
                mr.sharedMaterial=Store(mat,"Materials/"+label+".mat");
            }
            // Use the map's scanned boulders. Keep the centre clear for the cave route.
            for(int side=0;side<2;side++)
            for(int j=0;j<12;j++)
            {
                var proto=field.protos[new[]{2,3,4,0}[j%4]];
                if (!proto.prefab) continue;
                float t=j/11f;
                Vector3 edge=Vector3.Lerp(side==0?l:r,side==0?bl:br,t);
                float variation=Mathf.PerlinNoise(j*0.68f+id,side*3.25f+0.18f);
                float size=4.2f+variation*4.2f;
                var go=PrefabUtility.InstantiatePrefab(proto.prefab,root) as GameObject;
                var tr=go.transform;
                tr.localScale=Vector3.one*(size/Mathf.Max(0.1f,proto.lodSize));
                tr.rotation=Quaternion.LookRotation(flow)*Quaternion.Euler(variation*26f-13f,side*180f+variation*74f,12f-variation*25f);
                tr.position=edge+flow*(variation*4f+0.8f)+across*((side==0?-1:1)*(0.12f+variation)*2.5f)
                    -tr.TransformVector(proto.localBounds.center);
                PrefabUtility.RecordPrefabInstancePropertyModifications(tr);
                foreach(var renderer in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats=renderer.sharedMaterials;
                    for(int k=0;k<mats.Length;k++) mats[k]=Damp(mats[k]);
                    renderer.sharedMaterials=mats;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                }
            }
            // Falls that switched to simulated 3D strands get them again on every rebuild.
            if(SmileWaterfallBuilder.UsesStrands(id)) SmileWaterfallBuilder.Build(root,l,r,bl,br,id);
        }

        // Keep the walkable tunnel floor and arch. Pull the exposed upper shell
        // inside the cliff, behind the falling water, with a rough transition.
        static void Recess(int id)
        {
            var tr=GameObject.Find("SmileMap/WaterfallCaves/WaterfallCave_"+id+"/Shell");
            if(!tr) return;
            string source="Assets/SmileMap/Meshes/CaveNoise/SmileMap_WaterfallCaves_WaterfallCave_"+id+"_Shell_"+(id==1?"264":"144")+".asset";
            var original=AssetDatabase.LoadAssetAtPath<Mesh>(source);
            var mesh=Object.Instantiate(original);
            var v=mesh.vertices;
            Vector3 lip=id==1?new Vector3(721.78f,131.4f,2961.26f):new Vector3(1275.75f,84.56f,2735.74f);
            Vector3 flow=id==1?new Vector3(0.977f,0,0.213f):new Vector3(0.813f,0,-0.582f);
            float arch=id==1?102f:62f;
            for(int i=0;i<v.Length;i++)
            {
                Vector3 p=v[i];
                float projection=Vector3.Dot(p-lip,flow);
                float blend=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(arch,arch+5.5f,p.y));
                float retreat=1.5f+Mathf.PerlinNoise(p.z*0.39f,p.y*0.26f)*1.5f;
                if(projection>-retreat)
                    v[i]-=flow*((projection+retreat)*0.95f*blend);
            }
            mesh.vertices=v;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.name="RecessedGrotto"+id;
            var saved=Store(mesh,"Meshes/"+mesh.name+".asset");
            var filter=tr.GetComponent<MeshFilter>();
            filter.sharedMesh=saved;
            EditorUtility.SetDirty(filter);
            if(tr.TryGetComponent<MeshCollider>(out var collider) && (collider.sharedMesh==original || collider.sharedMesh==saved))
            {
                collider.sharedMesh=saved;
                EditorUtility.SetDirty(collider);
            }
            AssetDatabase.SaveAssetIfDirty(saved);
        }

        static Material Damp(Material source)
        {
            if(!source || source.name.StartsWith("SprayWet_")) return source;
            if(wet.TryGetValue(source,out var cached)) return cached;
            string key="SprayWet_"+AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            var m=new Material(source){name=key,enableInstancing=true};
            if(m.HasProperty("_BaseColor"))
            {
                var tint=m.GetColor("_BaseColor");
                m.SetColor("_BaseColor",tint*new Color(0.60f,0.70f,0.76f,1f));
            }
            if(m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness",0.57f);
            if(m.HasProperty("_SmoothnessRemapMin")) m.SetFloat("_SmoothnessRemapMin",0.31f);
            if(m.HasProperty("_SmoothnessRemapMax")) m.SetFloat("_SmoothnessRemapMax",0.67f);
            if(m.HasProperty("_NormalScale")) m.SetFloat("_NormalScale",1.14f);
            return wet[source]=Store(m,"Materials/"+key+".mat");
        }

        // Bake the HDRP current vectors in water-local XZ. The river ribbons
        // run west to east, so an X slice gives the two banks even at cuts.
        public static void BakeCurrents(WaterSurface w)
        {
            if (SmileRiverFlow.Apply(w)) return;   // rivers: current that follows the river bed
            bool river = w.surfaceType == WaterSurfaceType.River;
            if (w.name != "Lake" && w.name != "River_Upstream" && w.name != "River_Downstream") return;
            var mesh = w.GetComponent<MeshFilter>().sharedMesh;
            var b = mesh.bounds;
            int width = river ? 512 : 128;
            int height = river ? 256 : 128;
            var size = new Vector2(b.size.x, b.size.z);
            var center = new Vector2(b.center.x, b.center.z);
            var channel = new float[width];
            if (river)
            {
                var vertices = mesh.vertices;
                for (int i = 0; i < width; ++i)
                {
                    float x = b.min.x + size.x * (i + 0.5f) / width;
                    float lo = float.MaxValue, hi = float.MinValue;
                    foreach (var v in vertices)
                    {
                        if (Mathf.Abs(v.x - x) > 4f) continue;
                        lo = Mathf.Min(lo, v.z);
                        hi = Mathf.Max(hi, v.z);
                    }
                    channel[i] = lo <= hi ? (lo + hi) * 0.5f : channel[Mathf.Max(0, i - 1)];
                }
            }
            var pixels = new Color32[width * height];
            for (int i = 0; i < width; i++)
            {
                int left = Mathf.Max(0, i - 5), right = Mathf.Min(width - 1, i + 5);
                float bend = Mathf.Atan2(channel[right] - channel[left], (right - left) * size.x / width);
                float x = b.min.x + size.x * (i + 0.5f) / width;
                for (int j = 0; j < height; j++)
                {
                    float z = b.min.z + size.y * (j + 0.5f) / height;
                    float broad = Mathf.PerlinNoise(54f + x * 0.014f, 85f + z * 0.014f) - 0.5f;
                    float eddy = Mathf.PerlinNoise(13f + x * 0.047f, 62f + z * 0.047f) - 0.5f;
                    float angle = river ? bend + broad * 0.58f + eddy * 0.62f : 0.49f + broad * 1.65f + eddy * 0.53f;
                    if (!river)
                    {
                        // Align lake drift with each river before blending back into the wind.
                        Vector2 p = new Vector2(x, z);
                        float inlet = Vector2.Distance(p, new Vector2(-161.5f, 113.7f));
                        float outlet = Vector2.Distance(p, new Vector2(174.1f, -87.6f));
                        float weight = Mathf.SmoothStep(1f, 0f, Mathf.Min(inlet, outlet) / 55f);
                        angle = Mathf.Lerp(angle, inlet < outlet ? -0.72f : -0.37f, weight);
                    }
                    // HDRP stores normalized XY direction in RG and influence in B.
                    pixels[j * width + i] = new Color(0.5f + 0.5f * Mathf.Cos(angle), 0.5f + 0.5f * Mathf.Sin(angle), 1f, 1f);
                }
            }
            var map = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
                { name = w.name + "_Current", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            map.SetPixels32(pixels);
            map.Apply();
            map = Store(map, "Textures/" + map.name + ".asset");
            AssetDatabase.SaveAssetIfDirty(map);
            w.largeCurrentMap = w.ripplesCurrentMap = map;
            w.largeCurrentRegionExtent = w.ripplesCurrentRegionExtent = size;
            w.largeCurrentRegionOffset = w.ripplesCurrentRegionOffset = center;
            w.largeCurrentMapInfluence = river ? 0.96f : 0.83f;
            w.ripplesCurrentMapInfluence = river ? 0.7f : 0.34f;
        }

        [MenuItem("Tools/Smile Water/Rebuild lake, rivers and cascades")]
        public static void Rebuild()
        {
            var scene=EditorSceneManager.GetActiveScene();
            if(scene.path!="Assets/SmileMap/SmileMap.unity" || Application.isPlaying) return;
            var map=GameObject.Find("SmileMap").transform;
            var rocks=map.Find("WaterfallRocks").GetComponent<InstancedRockField>();
            var falls=map.Find("Waterfalls");
            var shader=Shader.Find("Smile/Water/Cascade");
            if(!shader || ShaderUtil.ShaderHasError(shader)) throw new System.InvalidOperationException("Cascade shader unavailable");
            wet.Clear();
            Recess(1); Recess(2);
            foreach(var w in Object.FindObjectsByType<WaterSurface>(FindObjectsInactive.Include))
            {
                if(w.gameObject.scene!=scene) continue;
                var filter=w.GetComponent<MeshFilter>();
                if (!filter) continue;
                switch(w.name)
                {
                    case "Lake":
                        filter.sharedMesh=Lake();
                        SmileLakeClimate.Configure(w,WaterSurfaceType.OceanSeaLake);
                        break;
                    case "River_Upstream":
                    case "River_Downstream":
                        filter.sharedMesh=River(w.name=="River_Upstream",w.transform,falls,rocks);
                        SmileLakeClimate.Configure(w,WaterSurfaceType.River);
                        break;
                    case "Canal_Water":
                        SmileLakeClimate.Configure(w,WaterSurfaceType.River);
                        break;
                    default:
                        if(!w.name.Contains("AirCave") || !w.name.EndsWith("_Water")) continue;
                        SmileLakeClimate.Configure(w,WaterSurfaceType.Pool);
                        break;
                }
                BakeCurrents(w);
                EditorUtility.SetDirty(w);
                EditorUtility.SetDirty(filter);
                EditorUtility.SetDirty(w.GetComponent<MeshRenderer>());
            }
            var branches=GameObject.Find("Branches_Water");
            if(branches && branches.scene==scene)
            {
                if(!branches.TryGetComponent<WaterSurface>(out var water)) water=branches.AddComponent<WaterSurface>();
                SmileLakeClimate.Configure(water,WaterSurfaceType.Pool);
                EditorUtility.SetDirty(water);
            }
            foreach(var proto in rocks.protos)
            foreach(var lod in proto.lods)
            foreach(var part in lod.parts)
            for(int k=0;k<part.materials.Length;k++) part.materials[k]=Damp(part.materials[k]);
            rocks.Build();
            EditorUtility.SetDirty(rocks);
            EditorSceneManager.MarkSceneDirty(scene);
            foreach(string path in new[]{"Meshes","Materials"})
                foreach(var guid in AssetDatabase.FindAssets("t:Object",new[]{Root+path}))
                {
                    string asset=AssetDatabase.GUIDToAssetPath(guid);
                    if(System.IO.Path.GetFileName(asset).StartsWith("Blue") || System.IO.Path.GetFileName(asset).StartsWith("Cascade") ||
                       System.IO.Path.GetFileName(asset).StartsWith("SprayWet_")) AssetDatabase.SaveAssetIfDirty(new GUID(guid));
                }
        }
    }
}
