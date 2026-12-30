using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Perfolizer.Horology;
using TFM.Barcodes.Benchmarks;

if (args is ["sizes"])
{
    OutputSizes.Print();
    return;
}

// Every operation here takes microseconds, so 100 ms iterations already average thousands of calls.
// Three processes each, because the JIT optimises from what it sees at run time, and so does not
// arrive at equally fast code in every process.
var config = DefaultConfig.Instance
    .AddJob(Job.Default.WithLaunchCount(3).WithWarmupCount(4).WithIterationCount(7).WithIterationTime(TimeInterval.FromMilliseconds(100)))
    .AddDiagnoser(MemoryDiagnoser.Default)
    .HideColumns(Column.Error, Column.RatioSD, Column.Gen0, Column.Gen1, Column.Gen2, Column.AllocRatio);

BenchmarkSwitcher.FromAssembly(typeof(Workloads).Assembly).Run(args, config);
