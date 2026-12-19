using System.Drawing;
namespace LiKanhaiTools;

// Compatibility entry point: never create alias-only partial resources or backup files.
public static class TacticAliasService
{
    public static AliasApplyResult Apply(string path,int slot)
    {
        var file=TacticDataService.Load(path);
        var name=TacticDataService.ReadRecord(file.Bytes,slot).Name;
        using var existing=TacticIndependentResourceService.ReadTitle(path,slot);
        using var big=existing is null?TacticTitleRenderer.Render(name,"赤红"):new Bitmap(existing);
        using var small=new Bitmap(big,512,128);
        var result=TacticTextureService.Apply(path,slot,big,small);
        return new(result.RdbPath,"",0,slot);
    }
    public static AliasDeleteResult Delete(string path,int slot)
    {
        var result=TacticIndependentResourceService.Delete(path,slot);
        return new(result.RdbPath,"",slot>=190);
    }
    public readonly record struct AliasApplyResult(string RdbPath,string BackupDirectory,int PairCount,int SlotId);
    public readonly record struct AliasDeleteResult(string RdbPath,string BackupDirectory,bool Removed);
}
