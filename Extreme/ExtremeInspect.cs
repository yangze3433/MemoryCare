using System;
using System.IO;
using System.Linq;
using MemoryCare.Extreme;

internal static class ExtremeInspect {
    static int Main(string[] args) {
        try {
            if(args.Length!=2||args[0]!="--inventory"){Console.Error.WriteLine("Read-only usage: ExtremeInspect.exe --inventory output.xml");return 2;}
            string path=Path.GetFullPath(args[1]);Directory.CreateDirectory(Path.GetDirectoryName(path));
            var options=new ExtremePreferences().Options();options.WhiteServices.Add("MongoDB");
            var plan=new ExtremePlan(options);plan.Export(path);
            Console.WriteLine("Read-only inventory: processes="+plan.Processes.Count+", verified="+plan.Processes.Count(p=>p.Verified)+", proposed application closes="+plan.Session.Changes.Count(c=>c.Kind==ChangeKind.CloseApplication)+", proposed service stops="+plan.ServicesToStop.Count);
            if(plan.BlockingReason!=null)Console.WriteLine("ENTRY BLOCKED: "+plan.BlockingReason);
            foreach(var service in plan.Services.Where(s=>s.Running&&!s.DependenciesKnown))Console.WriteLine("UNKNOWN DEPENDENCIES "+service.Name+" / "+service.InspectionError);
            foreach(var service in plan.Services.Where(s=>s.DependencySource.StartsWith("Registry")))Console.WriteLine("READ-ONLY REGISTRY DEPENDENCIES "+service.Name+" count="+service.Dependencies.Count);
            Console.WriteLine("Current user's Explorer desktop window verified="+ExtremeWindows.ExplorerRunning(options.Session,options.UserSid));
            foreach(var group in plan.Processes.Where(p=>plan.KeepProcesses[p.Pid]==null).GroupBy(p=>p.Name))Console.WriteLine("CANDIDATE "+group.Key+" count="+group.Count());
            Console.WriteLine("No operations executed. Saved "+path);return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
