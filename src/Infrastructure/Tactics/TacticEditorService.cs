using System.Drawing;
using System.IO;

namespace LiKanhaiTools;

public static class TacticEditorService
{
    public static TacticSaveResult Save(TacticFile file,TacticDraft draft,bool keepTemplate,Bitmap? main=null,Bitmap? small=null)
    {
        EnsureGameClosed(file.Path);
        var definition=TacticDataService.PrepareSave(file,draft,keepTemplate);
        var changes=new List<TacticFileChange>();
        if(main is not null && small is not null)
            changes.AddRange(TacticIndependentResourceService.Prepare(file.Path,draft.SlotId,main,small));
        // Definition is committed last; a failure restores all previously written resource files.
        changes.Add(definition);
        TacticFileTransaction.Commit(changes);
        definition.After.CopyTo(file.Bytes,0);
        return new(file.Path,"",draft.SlotId,definition.Before.Zip(definition.After).Count(p=>p.First!=p.Second),TacticDataService.ComputeSha256(definition.After));
    }

    public static TacticSaveResult Delete(TacticFile file,int slot)
    {
        EnsureGameClosed(file.Path);
        var definition=TacticDataService.PrepareDelete(file,slot);
        var changes=TacticIndependentResourceService.PrepareDelete(file.Path,slot).ToList();
        changes.Add(definition);
        TacticFileTransaction.Commit(changes);
        definition.After.CopyTo(file.Bytes,0);
        return new(file.Path,"",slot,definition.Before.Zip(definition.After).Count(p=>p.First!=p.Second),TacticDataService.ComputeSha256(definition.After));
    }

    public static void EnsureGameClosed(string path)
    {
        string root=Directory.GetParent(Path.GetDirectoryName(Path.GetFullPath(path))!)!.FullName;
        foreach(string exe in Directory.EnumerateFiles(root,"SAN14PK_*.exe"))PatchService.ThrowIfGameRunning(exe);
    }
}
