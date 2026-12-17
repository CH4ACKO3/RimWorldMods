using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace HuntingTrophies;

public class Trophy : Building
{
    private string key, subject, body, head, hair;
    private Group group;
    private Ledger registered;
    private Graphic figure, face, style, pedestal;
    private bool prepared;
    private int Tier => Array.IndexOf(Ledger.Defs,def.defName);
    public override string LabelNoCount => subject.NullOrEmpty() ? base.LabelNoCount : subject + " · " + def.label;

    internal void Setup(Pawn pawn, string id, Group category)
    {
        key = id;
        subject = Species.Name(pawn);
        group = category;
        if (pawn.RaceProps.Humanlike && pawn.story != null)
        {
            body = pawn.story.bodyType?.bodyNakedGraphicPath;
            head = pawn.story.headType?.graphicPath;
            hair = pawn.story.hairDef?.texPath;
        }
        else if (pawn.kindDef?.lifeStages.Count > 0)
        {
            var stage = pawn.ageTracker?.CurKindLifeStage ?? pawn.kindDef.lifeStages[^1];
            var female = pawn.gender == Gender.Female ? stage.femaleGraphicData : null;
            body = female?.texPath ?? stage.bodyGraphicData?.texPath
                ?? pawn.kindDef.lifeStages[^1].bodyGraphicData?.texPath;
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref key, "trophyKey");
        Scribe_Values.Look(ref subject, "subject");
        Scribe_Values.Look(ref group, "trophyGroup");
        Scribe_Values.Look(ref body, "subjectBody");
        Scribe_Values.Look(ref head, "subjectHead");
        Scribe_Values.Look(ref hair, "subjectHair");
    }

    private void Track(bool active)
    {
        Ledger ledger = active && Spawned && Faction == Faction.OfPlayer && key != null
            ? Current.Game.GetComponent<Ledger>() : null;
        if (registered == ledger) return;
        registered?.Register(key,Tier,-1);
        registered = ledger;
        registered?.Register(key,Tier,1);
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map,respawningAfterLoad);
        Track(true);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Track(false);
        base.DeSpawn(mode);
    }

    public override void Notify_MyMapRemoved()
    {
        Track(false);
        base.Notify_MyMapRemoved();
    }

    public override void SetFaction(Faction newFaction, Pawn recruiter = null)
    {
        base.SetFaction(newFaction,recruiter);
        Track(true);
    }

    public override string GetInspectString()
    {
        string text = base.GetInspectString();
        if (key == null) return text;
        return (text.NullOrEmpty() ? "" : text + "\n") + $"对 {subject} 造成伤害 +{5*(Tier+1)}%，受到伤害 −{5*(Tier+1)}%\n"
            + Current.Game.GetComponent<Ledger>().Progress(key,group);
    }

    private Graphic Layer(string path, string facing, float size)
    {
        if (path.NullOrEmpty()) return null;
        if (ContentFinder<Texture2D>.Get(path + facing,false) != null) path += facing;
        else if (ContentFinder<Texture2D>.Get(path,false) == null) return null;
        return GraphicDatabase.Get<Graphic_Single>(path,ShaderDatabase.Cutout,Vector2.one*size,def.graphicData.color);
    }

    private static readonly System.Collections.Generic.Dictionary<Texture2D, float> Bottoms = new();
    private const float PortraitScale = .8f;
    private float figureOffset;

    private static float Bottom(Graphic graphic)
    {
        if (graphic.MatSingle.mainTexture is not Texture2D texture) return .25f;
        if (Bottoms.TryGetValue(texture, out float bottom)) return bottom;
        bottom = .25f;
        try
        {
            int first = Array.FindIndex(texture.GetPixels32(), pixel => pixel.a >= 128);
            if (first >= 0) bottom = (float)(first / texture.width) / texture.height;
        }
        catch (InvalidOperationException) { /* Some mod textures have no readable pixels. */ }
        return Bottoms[texture] = bottom;
    }

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        if (!prepared)
        {
            prepared = true;
            figure = Layer(body,head == null ? "_east" : "_south",head == null ? 1.05f : .95f * PortraitScale);
            face = Layer(head,"_south",.95f * PortraitScale);
            style = Layer(hair,"_south",.95f * PortraitScale);
            pedestal = GraphicDatabase.Get<Graphic_Single>("HuntingTrophies/" + def.defName.Substring(3),
                ShaderDatabase.Cutout, new Vector2(1f, 240f / 512f), Color.white);
            if (figure != null) figureOffset = (.5f - Bottom(figure)) * figure.drawSize.y - .16f;
        }
        if (figure == null || (head != null && face == null))
        {
            base.DrawAt(drawLoc,flip);
            return;
        }
        pedestal.Draw(drawLoc + new Vector3(0,0,-.255f),Rot4.North,this);
        drawLoc += new Vector3(0,.004f,figureOffset);
        figure.Draw(drawLoc,Rot4.North,this);
        drawLoc += new Vector3(0,.004f,.235f * PortraitScale);
        face?.Draw(drawLoc,Rot4.North,this);
        drawLoc.y += .004f;
        style?.Draw(drawLoc,Rot4.North,this);
    }
}
