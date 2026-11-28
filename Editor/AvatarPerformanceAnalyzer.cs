using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

public class AvatarPerformanceAnalyzer : EditorWindow
{
    private VRCAvatarDescriptor targetAvatar;
    private Vector2 scrollPosition;
    private Dictionary<string, ParameterInfo> combinedParameters = new Dictionary<string, ParameterInfo>();
    private PerformanceStats stats = new PerformanceStats();

    private bool showParameters = false;
    private GUIStyle labelStyle;
    private bool stylesInitialized = false;

    // VRChatのビルトインパラメータ（除外対象：これらは256bitの制限に含まれません）
    private static readonly HashSet<string> BuiltInParameters = new HashSet<string>
    {
        "IsLocal", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight",
        "AngularY", "VelocityX", "VelocityY", "VelocityZ", "Upright", "Grounded", "Seated", "AFK",
        "TrackingType", "VRMode", "MuteSelf", "InStation", "AvatarVersion"
    };

    public class ParameterInfo
    {
        public string Name;
        public int BitSize;
        public string Source; // "Base", "[MA] Parameter", "[MA] MergeAnimator"
        public string TypeName;
        public Color DisplayColor;
    }

    public class PerformanceStats
    {
        public int Polygons;
        public int SkinnedMeshCount;
        public int MeshRendererCount;
        public int MaterialCount;
        public int AnimatorCount;
        public int BoneCount;
        public int LightCount;
        public int ParticleSystemCount;
        public int PhysBoneComponentCount;
        public int PhysBoneColliderCount;
        public int PhysBoneTransformCount;

        // VRChatのより詳細な集計用
        public int ContactCount;
        public int ConstraintsCount;
        public int ConstraintDepth;
        public int TrailRendererCount;
        public int ClothCount;
        public int ClothMaxVertices;
        public int ColliderCount;
        public int RigidbodyCount;
        public int AudioSourceCount;
        public int ParticleMaxCount;
        public int ParticleMaxMeshPolyCount;
        public bool ParticleTrailsEnabled;
        public bool ParticleCollisionEnabled;
        public Vector3 BoundsSize;
        public int PhysBoneCollisionCheckCount;
    }

    [MenuItem("Tools/Mitsuki/Avatar Performance Analyzer")]
    public static void ShowWindow()
    {
        GetWindow<AvatarPerformanceAnalyzer>("Avatar Perf Analyzer");
    }

    private void InitStyles()
    {
        if (stylesInitialized) return;
        
        labelStyle = new GUIStyle(EditorStyles.label);
        if (ColorUtility.TryParseHtmlString("#4cc6d8", out Color cyanCol))
        {
            labelStyle.normal.textColor = cyanCol;
        }
        else
        {
            labelStyle.normal.textColor = Color.cyan;
        }
        labelStyle.fontStyle = FontStyle.Bold;
        
        stylesInitialized = true;
    }

    private void OnGUI()
    {
        InitStyles();

        GUILayout.Label("VRChat Avatar Performance Analyzer", EditorStyles.boldLabel);

        targetAvatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField("Target Avatar", targetAvatar, typeof(VRCAvatarDescriptor), true);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Active(選択中)から自動取得", GUILayout.Height(30)))
        {
            if (Selection.activeGameObject != null)
            {
                targetAvatar = Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>();
                if (targetAvatar != null)
                {
                    AnalyzeAvatar();
                }
            }
        }

        if (targetAvatar != null)
        {
            if (GUILayout.Button("データを再解析", GUILayout.Height(30)))
            {
                AnalyzeAvatar();
            }
        }
        GUILayout.EndHorizontal();

        if (targetAvatar == null)
        {
            EditorGUILayout.HelpBox("アバターを選択してください (VRCAvatarDescriptorを持つオブジェクト)", MessageType.Info);
            return;
        }

        scrollPosition = GUILayout.BeginScrollView(scrollPosition);

        // UIの最上部にパラメーターを配置
        DrawExpressionParametersSummary();

        // 将来のVRAM等の詳細計算用ボタン
        GUILayout.Space(15);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("非圧縮サイズ・VRAMなどを取得 (詳細読み込み)", GUILayout.Height(30)))
        {
            Debug.Log("将来アップデートで実装予定！ （※計算時にエディタが一時フリーズする可能性があります）");
        }
        GUILayout.EndHorizontal();

        // その下にパフォーマンス画面を配置
        DrawPerformanceStats();

        GUILayout.EndScrollView();
    }

    private void AnalyzeAvatar()
    {
        if (targetAvatar == null) return;
        
        CalculatePerformance();
        CalculateParameters();
    }

    private void CalculatePerformance()
    {
        stats = new PerformanceStats();
        GameObject root = targetAvatar.gameObject;

        Transform[] allTransforms = root.GetComponentsInChildren<Transform>(true);
        HashSet<Material> uniqueMaterials = new HashSet<Material>();

        Bounds totalBounds = new Bounds(root.transform.position, Vector3.zero);
        bool firstBounds = true;

        foreach (Transform t in allTransforms)
        {
            if (t.gameObject.CompareTag("EditorOnly")) continue;

            stats.BoneCount++;

            SkinnedMeshRenderer smr = t.GetComponent<SkinnedMeshRenderer>();
            if (smr != null)
            {
                stats.SkinnedMeshCount++;
                if (smr.sharedMesh != null)
                {
                    stats.Polygons += smr.sharedMesh.triangles.Length / 3;
                }
                foreach (var mat in smr.sharedMaterials)
                {
                    if (mat != null) uniqueMaterials.Add(mat);
                }

                if (firstBounds) { totalBounds = smr.bounds; firstBounds = false; }
                else { totalBounds.Encapsulate(smr.bounds); }
            }

            MeshRenderer mr = t.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                stats.MeshRendererCount++;
                MeshFilter mf = t.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    stats.Polygons += mf.sharedMesh.triangles.Length / 3;
                }
                foreach (var mat in mr.sharedMaterials)
                {
                    if (mat != null) uniqueMaterials.Add(mat);
                }

                if (firstBounds) { totalBounds = mr.bounds; firstBounds = false; }
                else { totalBounds.Encapsulate(mr.bounds); }
            }

            if (t.GetComponent<Animator>() != null) stats.AnimatorCount++;
            if (t.GetComponent<Light>() != null) stats.LightCount++;

            // Particles
            ParticleSystem ps = t.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                stats.ParticleSystemCount++;
                stats.ParticleMaxCount += ps.main.maxParticles;
                if (ps.collision.enabled) stats.ParticleCollisionEnabled = true;
                if (ps.trails.enabled) stats.ParticleTrailsEnabled = true;

                var renderer = t.GetComponent<ParticleSystemRenderer>();
                if (renderer != null && renderer.renderMode == ParticleSystemRenderMode.Mesh && renderer.mesh != null)
                {
                    stats.ParticleMaxMeshPolyCount += (renderer.mesh.triangles.Length / 3) * ps.main.maxParticles;
                }
            }

            // PhysBones
            var pb = t.GetComponent<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>();
            if (pb != null)
            {
                stats.PhysBoneComponentCount++;
                Transform rootTx = pb.rootTransform != null ? pb.rootTransform : t;
                int transformCount = rootTx.GetComponentsInChildren<Transform>(true).Length;
                stats.PhysBoneTransformCount += transformCount;
                
                if (pb.colliders != null && pb.colliders.Count > 0)
                {
                    stats.PhysBoneCollisionCheckCount += transformCount * pb.colliders.Count;
                }
            }

            if (t.GetComponent<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider>() != null)
            {
                stats.PhysBoneColliderCount++;
            }

            // Contacts
            if (t.GetComponent<VRC.SDK3.Dynamics.Contact.Components.VRCContactSender>() != null || 
                t.GetComponent<VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver>() != null)
            {
                stats.ContactCount++;
            }

            // Constraints
            if (t.GetComponent<UnityEngine.Animations.IConstraint>() != null)
            {
                stats.ConstraintsCount++;
            }

            // Trail Renderers
            if (t.GetComponent<TrailRenderer>() != null) stats.TrailRendererCount++;

            // Cloth
            Cloth cloth = t.GetComponent<Cloth>();
            if (cloth != null)
            {
                stats.ClothCount++;
                if (cloth.vertices != null) stats.ClothMaxVertices += cloth.vertices.Length;
            }

            // Colliders (Exclude PhysBone colliders as standard collider checks look at generic colliders usually)
            Collider col = t.GetComponent<Collider>();
            if (col != null && t.GetComponent<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider>() == null)
            {
                stats.ColliderCount++;
            }

            // Rigidbodies & AudioSources
            if (t.GetComponent<Rigidbody>() != null) stats.RigidbodyCount++;
            if (t.GetComponent<AudioSource>() != null) stats.AudioSourceCount++;
        }

        stats.MaterialCount = uniqueMaterials.Count;
        stats.BoundsSize = totalBounds.size;
        
        // 簡易的なコンストレイントの深さ（厳密には再帰的チェックが必要）
        stats.ConstraintDepth = stats.ConstraintsCount > 0 ? 1 : 0; 
    }

    private void CalculateParameters()
    {
        combinedParameters.Clear();

        // 1. Base Parameters
        if (targetAvatar.expressionParameters != null)
        {
            foreach (var p in targetAvatar.expressionParameters.parameters)
            {
                if (string.IsNullOrEmpty(p.name)) continue;
                if (BuiltInParameters.Contains(p.name)) continue; // VRC built-in params take 0 bits
                AddOrUpdateParameter(p.name, GetVrcParamTypeCost(p.valueType), p.valueType.ToString(), "Base", Color.white);
            }
        }

        // 2. MA Parameters & Merge Animator
        Assembly maAssembly = GetModularAvatarAssembly();
        if (maAssembly != null)
        {
            ProcessMAParameters(maAssembly);
            ProcessMAMergeAnimators(maAssembly);
        }
    }

    private void ProcessMAParameters(Assembly maAssembly)
    {
        Type maParamType = maAssembly.GetType("nadena.dev.modular_avatar.core.ModularAvatarParameters");
        if (maParamType == null) return;

        Component[] maParamComponents = targetAvatar.GetComponentsInChildren(maParamType, true);
        foreach (Component c in maParamComponents)
        {
            if (c.gameObject.CompareTag("EditorOnly")) continue;

            FieldInfo paramField = maParamType.GetField("parameters");
            if (paramField != null)
            {
                var parameterList = paramField.GetValue(c) as System.Collections.IList;
                if (parameterList != null)
                {
                    foreach (var paramConfig in parameterList)
                    {
                        Type configType = paramConfig.GetType();
                        string nameOrPrefix = configType.GetField("nameOrPrefix")?.GetValue(paramConfig) as string;
                        object syncTypeObj = configType.GetField("syncType")?.GetValue(paramConfig);
                        
                        if (!string.IsNullOrEmpty(nameOrPrefix) && syncTypeObj != null)
                        {
                            string syncTypeStr = syncTypeObj.ToString();
                            int bitCost = GetMaSyncTypeCost(syncTypeStr);
                            
                            if (bitCost > 0)
                            {
                                AddOrUpdateParameter(nameOrPrefix, bitCost, syncTypeStr, "[MA] Parameter", new Color(0.3f, 0.8f, 1f));
                            }
                        }
                    }
                }
            }
        }
    }

    private void ProcessMAMergeAnimators(Assembly maAssembly)
    {
        Type maMergeAnimType = maAssembly.GetType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
        if (maMergeAnimType == null) return;

        Component[] maMergeAnimComponents = targetAvatar.GetComponentsInChildren(maMergeAnimType, true);
        foreach (Component c in maMergeAnimComponents)
        {
            if (c.gameObject.CompareTag("EditorOnly")) continue;

            FieldInfo animField = maMergeAnimType.GetField("animator");
            if (animField != null)
            {
                RuntimeAnimatorController rac = animField.GetValue(c) as RuntimeAnimatorController;
                if (rac != null)
                {
                    foreach (var p in rac.animationClips) { } // dummy

                    var controller = rac as UnityEditor.Animations.AnimatorController;
                    if (controller != null)
                    {
                        foreach (var param in controller.parameters)
                        {
                            if (BuiltInParameters.Contains(param.name)) continue;

                            int bitCost = GetAnimatorParamCost(param.type);
                            if (bitCost > 0)
                            {
                                AddOrUpdateParameter(param.name, bitCost, param.type.ToString(), "[MA] MergeAnimator", new Color(0.5f, 1f, 0.5f), true);
                            }
                        }
                    }
                }
            }
        }
    }

    private void AddOrUpdateParameter(string name, int bits, string typeName, string source, Color color, bool onlyIfNotExists = false)
    {
        if (combinedParameters.ContainsKey(name))
        {
            if (!onlyIfNotExists)
            {
                var existing = combinedParameters[name];
                if (bits > existing.BitSize)
                {
                    existing.BitSize = bits;
                    existing.TypeName = typeName;
                    existing.Source = source;
                    existing.DisplayColor = color;
                }
            }
        }
        else
        {
            combinedParameters[name] = new ParameterInfo
            {
                Name = name,
                BitSize = bits,
                Source = source,
                TypeName = typeName,
                DisplayColor = color
            };
        }
    }

    private int GetVrcParamTypeCost(VRCExpressionParameters.ValueType type)
    {
        switch (type)
        {
            case VRCExpressionParameters.ValueType.Bool: return 1;
            case VRCExpressionParameters.ValueType.Int: return 8;
            case VRCExpressionParameters.ValueType.Float: return 8;
            default: return 0;
        }
    }

    private int GetMaSyncTypeCost(string syncType)
    {
        if (syncType == "Bool") return 1;
        if (syncType == "Int") return 8;
        if (syncType == "Float") return 8;
        return 0; // NotSynced etc
    }

    private int GetAnimatorParamCost(AnimatorControllerParameterType type)
    {
        switch (type)
        {
            case AnimatorControllerParameterType.Bool: return 1;
            case AnimatorControllerParameterType.Int: return 8;
            case AnimatorControllerParameterType.Float: return 8;
            default: return 0; // Trigger etc
        }
    }

    private Assembly GetModularAvatarAssembly()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name == "nadena.dev.modular-avatar.core")
            {
                return assembly;
            }
        }
        return null;
    }

    private Color GetValueColor(int value, int poorLimit)
    {
        if (value > poorLimit) return new Color(1f, 0.3f, 0.3f); // Red (Very Poor)
        if (value > Mathf.Max(poorLimit * 0.6f, 1)) return new Color(1f, 0.6f, 0f); // Orange (Poor)
        return new Color(0.2f, 0.8f, 0.2f); // Green (Excellent / Good)
    }

    private void DrawExpressionParametersSummary()
    {
        int totalBits = combinedParameters.Values.Sum(p => p.BitSize);

        // VRChatのダークブルー背景
        Rect headerRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(50));
        if (Event.current.type == EventType.Repaint)
        {
            EditorGUI.DrawRect(headerRect, new Color(0.15f, 0.16f, 0.20f));
        }

        GUILayout.Space(15);
        EditorGUILayout.BeginVertical();
        GUILayout.Space(5);
        GUILayout.Label("EXPRESSION PARAMETERS", labelStyle);
        
        GUIStyle valStyle = new GUIStyle(EditorStyles.label);
        valStyle.fontStyle = FontStyle.Bold;
        valStyle.fontSize = 14;
        valStyle.normal.textColor = totalBits > 256 ? new Color(1f, 0.3f, 0.3f) : new Color(0.2f, 0.8f, 0.2f);
        
        GUILayout.Label($"{totalBits}/256", valStyle);
        EditorGUILayout.EndVertical();

        GUILayout.FlexibleSpace();

        EditorGUILayout.BeginVertical();
        GUILayout.Space(10);
        if (GUILayout.Button(showParameters ? "詳細を隠す" : "詳細を表示", GUILayout.Width(100), GUILayout.Height(30)))
        {
            showParameters = !showParameters;
        }
        EditorGUILayout.EndVertical();
        GUILayout.Space(10);

        EditorGUILayout.EndHorizontal();
        GUILayout.Space(2); // 隙間

        if (showParameters)
        {
            DrawParameterList();
        }
    }

    private void DrawParameterList()
    {
        EditorGUILayout.BeginVertical("box");

        GUILayout.BeginHorizontal();
        GUILayout.Label("Parameter Name", EditorStyles.boldLabel, GUILayout.Width(180));
        GUILayout.Label("Type", EditorStyles.boldLabel, GUILayout.Width(60));
        GUILayout.Label("Bits", EditorStyles.boldLabel, GUILayout.Width(40));
        GUILayout.Label("Source", EditorStyles.boldLabel);
        GUILayout.EndHorizontal();

        var sortedParams = combinedParameters.Values
            .OrderByDescending(p => p.BitSize)
            .ThenBy(p => p.Name).ToList();

        foreach (var p in sortedParams)
        {
            GUILayout.BeginHorizontal();
            
            GUIStyle style = new GUIStyle(EditorStyles.label);
            style.normal.textColor = p.DisplayColor;
            
            GUILayout.Label(p.Name, style, GUILayout.Width(180));
            
            GUI.color = Color.white;
            GUILayout.Label(p.TypeName, GUILayout.Width(60));
            GUILayout.Label(p.BitSize.ToString(), GUILayout.Width(40));
            
            GUI.color = p.DisplayColor;
            GUILayout.Label(p.Source);
            GUI.color = Color.white;

            GUILayout.EndHorizontal();
        }

        EditorGUILayout.EndVertical();
        GUILayout.Space(10);
    }

    private void DrawTextRow(string label1, string val1Str, Color val1Col, 
                             string label2, string val2Str, Color val2Col, 
                             bool isEven)
    {
        Rect rowRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(50));
        if (Event.current.type == EventType.Repaint)
        {
            Color bgColor = isEven ? new Color(0.20f, 0.22f, 0.28f) : new Color(0.17f, 0.18f, 0.24f);
            EditorGUI.DrawRect(rowRect, bgColor);
        }

        GUILayout.Space(15); 
        // Col 1
        EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        GUILayout.Space(5);
        GUILayout.Label(label1, labelStyle);
        GUIStyle s1 = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold, fontSize = 14 };
        s1.normal.textColor = val1Col;
        GUILayout.Label(val1Str, s1);
        EditorGUILayout.EndVertical();

        // Col 2
        EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        GUILayout.Space(5);
        if (!string.IsNullOrEmpty(label2))
        {
            GUILayout.Label(label2, labelStyle);
            GUIStyle s2 = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold, fontSize = 14 };
            s2.normal.textColor = val2Col;
            GUILayout.Label(val2Str, s2);
        }
        else
        {
            GUILayout.Label("", labelStyle);
        }
        EditorGUILayout.EndVertical();

        EditorGUILayout.EndHorizontal();
    }

    private void DrawPerformanceStats()
    {
        GUILayout.Space(15);

        DrawTextRow(
            "パーティクルシステムの数", $"{stats.ParticleSystemCount}/16", GetValueColor(stats.ParticleSystemCount, 16),
            "最大パーティクルの数", $"{stats.ParticleMaxCount:N0}/2,500", GetValueColor(stats.ParticleMaxCount, 2500),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "メッシュパーティクルの三角ポリゴン数", $"{stats.ParticleMaxMeshPolyCount:N0}/5,000", GetValueColor(stats.ParticleMaxMeshPolyCount, 5000),
            "パーティクルトレイル", stats.ParticleTrailsEnabled ? "あり/あり" : "なし/あり", stats.ParticleTrailsEnabled ? new Color(1f, 0.6f, 0f) : new Color(0.2f, 0.8f, 0.2f),
            false
        );
        GUILayout.Space(2);

        DrawTextRow(
            "パーティクルの衝突", stats.ParticleCollisionEnabled ? "あり/あり" : "なし/あり", stats.ParticleCollisionEnabled ? new Color(1f, 0.6f, 0f) : new Color(0.2f, 0.8f, 0.2f),
            "トレイルレンダラーの数", $"{stats.TrailRendererCount}/8", GetValueColor(stats.TrailRendererCount, 8),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "CLOTH メッシュの数", $"{stats.ClothCount}/1", GetValueColor(stats.ClothCount, 1),
            "CLOTH の最大頂点の数", $"{stats.ClothMaxVertices:N0}/200", GetValueColor(stats.ClothMaxVertices, 200),
            false
        );
        GUILayout.Space(2);

        DrawTextRow(
            "コライダーの数", $"{stats.ColliderCount}/8", GetValueColor(stats.ColliderCount, 8),
            "リジッドボディの数", $"{stats.RigidbodyCount}/8", GetValueColor(stats.RigidbodyCount, 8),
            true
        );
        GUILayout.Space(2);

        // RAYCASTSは固定値0として表示しておきます
        DrawTextRow(
            "オーディオソースの数", $"{stats.AudioSourceCount}/8", GetValueColor(stats.AudioSourceCount, 8),
            "RAYCASTS", "0/15", new Color(0.2f, 0.8f, 0.2f),
            false
        );
        GUILayout.Space(2);

        string boundsStr = $"({stats.BoundsSize.x:F2}, {stats.BoundsSize.y:F2}, {stats.BoundsSize.z:F2})/(5.00, 6.00, 5.00)";
        bool isBoundsPoor = stats.BoundsSize.x > 5f || stats.BoundsSize.y > 6f || stats.BoundsSize.z > 5f;
        Color boundsCol = isBoundsPoor ? new Color(1f, 0.3f, 0.3f) : new Color(0.2f, 0.8f, 0.2f);
        
        DrawTextRow(
            "範囲 (BOUNDS)", boundsStr, boundsCol,
            "スキンドメッシュの数", $"{stats.SkinnedMeshCount}/16", GetValueColor(stats.SkinnedMeshCount, 16),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "基本メッシュの数", $"{stats.MeshRendererCount}/24", GetValueColor(stats.MeshRendererCount, 24),
            "マテリアルスロットの数", $"{stats.MaterialCount}/32", GetValueColor(stats.MaterialCount, 32),
            false
        );
        GUILayout.Space(2);

        DrawTextRow(
            "PHYSBONE コンポーネントの数", $"{stats.PhysBoneComponentCount}/32", GetValueColor(stats.PhysBoneComponentCount, 32),
            "PHYSBONE トランスフォームの数", $"{stats.PhysBoneTransformCount}/256", GetValueColor(stats.PhysBoneTransformCount, 256),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "PHYSBONE コライダーの数", $"{stats.PhysBoneColliderCount}/32", GetValueColor(stats.PhysBoneColliderCount, 32),
            "PHYSBONE 衝突チェックの数", $"{stats.PhysBoneCollisionCheckCount}/512", GetValueColor(stats.PhysBoneCollisionCheckCount, 512),
            false
        );
        GUILayout.Space(2);

        DrawTextRow(
            "コンタクトの数", $"{stats.ContactCount}/32", GetValueColor(stats.ContactCount, 32),
            "コンストレイントの数", $"{stats.ConstraintsCount}/350", GetValueColor(stats.ConstraintsCount, 350),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "コンストレイントの深さ", $"{stats.ConstraintDepth}/100", GetValueColor(stats.ConstraintDepth, 100),
            "アニメーターの数", $"{stats.AnimatorCount}/32", GetValueColor(stats.AnimatorCount, 32),
            false
        );
        GUILayout.Space(2);

        DrawTextRow(
            "ボーンの数", $"{stats.BoneCount}/400", GetValueColor(stats.BoneCount, 400),
            "ライトの数", $"{stats.LightCount}/1", GetValueColor(stats.LightCount, 1),
            true
        );
        GUILayout.Space(2);

        DrawTextRow(
            "ポリゴン数", $"{stats.Polygons:N0}/70,000", GetValueColor(stats.Polygons, 70000),
            "", "", Color.white,
            false
        );
    }
}
