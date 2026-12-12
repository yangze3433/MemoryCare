using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;

// Measurements are diagnostics, never a fabricated performance acceptance gate.
internal static class VmResources {
    [StructLayout(LayoutKind.Sequential)]struct PerformanceInfo {
        public uint Size;public UIntPtr CommitTotal,CommitLimit,CommitPeak,PhysicalTotal,PhysicalAvailable,SystemCache,KernelTotal,KernelPaged,KernelNonpaged,PageSize;public uint Handles,Processes,Threads;
    }
    [DllImport("psapi.dll",SetLastError=true)]static extern bool GetPerformanceInfo(ref PerformanceInfo info,uint size);
    internal static XElement Capture(string stage){
        var result=new XElement("Resources",new XAttribute("stage",stage),new XAttribute("utc",DateTime.UtcNow.ToString("o")));
        try {
            var info=new PerformanceInfo{Size=(uint)Marshal.SizeOf(typeof(PerformanceInfo))};if(!GetPerformanceInfo(ref info,info.Size))throw new Win32Exception(Marshal.GetLastWin32Error());ulong page=info.PageSize.ToUInt64();
            result.Add(new XAttribute("physicalTotalBytes",info.PhysicalTotal.ToUInt64()*page),new XAttribute("physicalAvailableBytes",info.PhysicalAvailable.ToUInt64()*page),new XAttribute("commitUsedBytes",info.CommitTotal.ToUInt64()*page),new XAttribute("commitLimitBytes",info.CommitLimit.ToUInt64()*page),new XAttribute("systemCacheBytes",info.SystemCache.ToUInt64()*page),new XAttribute("processes",info.Processes),new XAttribute("threads",info.Threads),new XAttribute("handles",info.Handles));
            var buffer=new byte[4*1024*1024];for(int i=0;i<buffer.Length;i++)buffer[i]=(byte)(i%251);var samples=new double[5];
            using(var hash=SHA256.Create()){
                var expected=hash.ComputeHash(buffer);
                for(int sample=0;sample<samples.Length;sample++){
                    byte[] actual=null;var timer=Stopwatch.StartNew();for(int iteration=0;iteration<16;iteration++)actual=hash.ComputeHash(buffer);timer.Stop();
                    if(!actual.SequenceEqual(expected))throw new InvalidOperationException("Hash workload verification failed.");samples[sample]=timer.Elapsed.TotalMilliseconds;
                }
            }
            result.Add(new XElement("CpuWorkload",new XAttribute("name","SHA256-64MiB"),new XAttribute("rounds",samples.Length),new XAttribute("medianMilliseconds",samples.OrderBy(x=>x).ElementAt(samples.Length/2)),samples.Select((value,index)=>new XElement("Sample",new XAttribute("index",index),new XAttribute("milliseconds",value)))));
        }catch(Exception error){result.SetAttributeValue("error",error.GetType().Name+": "+error.Message);}
        return result;
    }
}
