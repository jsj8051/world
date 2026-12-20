// H3 原生层 P/Invoke 声明：只做「函数签名 ↔ 原生符号」映射与原生库定位，不夹带逻辑（参数校验、错误转异常在 H3.cs）。
// 原生库：native/h3/h3.dll（MinGW Release，运行期只依赖 KERNEL32 + UCRT，Win10+ 直接可加载；重编译见 native/h3/rebuild.sh）。
// 调用约定 cdecl。数据结构与 h3api.h 逐字节一致：H3Index = uint64（含五边形，0 = 无效）；
// LatLng 单位是弧度——字段名没有单位后缀，h3api.h 定义为 radians；CellBoundary 内联 verts[10]（五边形 5 + 5 边穿越）。
// 上游原文注释（Apache-2.0）在 native/h3/h3api.h，这里只补「我们怎么接的」。

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace World.Utils.H3
{
    /// <summary>H3 原生层：DllImport 声明 + 库定位解析器。internal，勿直接从业务代码使用。</summary>
    internal static class H3Native
    {
        /// <summary>DllImport 用的库名（.NET 在 Windows 上会自动补 .dll）。</summary>
        private const string Lib = "h3";

        /// <summary>在程序集上注册原生库解析器。静态构造先于任何 P/Invoke 执行，保证首次调用前解析器已就位。</summary>
        static H3Native()
        {
            NativeLibrary.SetDllImportResolver(typeof(H3Native).Assembly, Resolve);
        }

        /// <summary>
        /// h3.dll 查找顺序（找到即返回句柄，全落空返回 Zero 让运行时走默认探测）：
        ///   1) 程序集输出目录（Godot 运行 = .godot/mono/temp/bin/Debug；测试宿主 = 测试工程输出目录），
        ///      World.Simulation.csproj 的 None+CopyToOutputDirectory 已把 native/h3/h3.dll 拷过去；
        ///   2) 模拟程序集所在目录（宿主与模拟项目输出路径不同时）；
        ///   3) 环境变量 H3_NATIVE_PATH 指定的完整路径（测试 / 特殊部署的逃生门）。
        /// </summary>
        private static IntPtr Resolve(string libraryName, System.Reflection.Assembly assembly,
                                      DllImportSearchPath? searchPath)
        {
            if (!string.Equals(libraryName, Lib, StringComparison.Ordinal))
                return IntPtr.Zero;

            string baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                IntPtr h = TryLoad(Path.Combine(baseDir, Lib + ".dll"));
                if (h != IntPtr.Zero) return h;
            }

            string assemblyDirectory = Path.GetDirectoryName(assembly.Location);
            if (!string.IsNullOrEmpty(assemblyDirectory) && assemblyDirectory != baseDir)
            {
                IntPtr h = TryLoad(Path.Combine(assemblyDirectory, Lib + ".dll"));
                if (h != IntPtr.Zero) return h;
            }

            string env = Environment.GetEnvironmentVariable("H3_NATIVE_PATH");
            if (!string.IsNullOrEmpty(env))
            {
                IntPtr h = TryLoad(env);
                if (h != IntPtr.Zero) return h;
            }

            return IntPtr.Zero;
        }

        private static IntPtr TryLoad(string fullPath)
        {
            return File.Exists(fullPath) ? NativeLibrary.Load(fullPath) : IntPtr.Zero;
        }

        /// <summary>单个格子边界：顶点数 + 固定 10 个顶点。blittable，与 C 端 <c>CellBoundary</c> 逐字节一致
        /// （int 后有 4 字节填充，整体 168 字节），按值传引用零拷贝。</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct CellBoundary
        {
            public int NumVerts;
            public LatLng V0;
            public LatLng V1;
            public LatLng V2;
            public LatLng V3;
            public LatLng V4;
            public LatLng V5;
            public LatLng V6;
            public LatLng V7;
            public LatLng V8;
            public LatLng V9;

            /// <summary>取出前 NumVerts 个顶点（边界顶点按逆时针顺序）。</summary>
            public LatLng[] TakeVerts()
            {
                int n = Math.Clamp(NumVerts, 0, 10);
                var arr = new LatLng[n];
                var all = new[] { V0, V1, V2, V3, V4, V5, V6, V7, V8, V9 };
                for (int i = 0; i < n; i++) arr[i] = all[i];
                return arr;
            }
        }

        internal const uint ESuccess = 0;

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint latLngToCell(ref LatLng g, int res, out ulong h3);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToLatLng(ulong h3, out LatLng g);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToBoundary(ulong h3, out CellBoundary boundary);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint maxGridDiskSize(int k, out long outSize);

        // 安全 k-ring：自动绕过五边形；结果可能少于理论最大值，空槽填 0。
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridDisk(ulong origin, int k, [In, Out] ulong[] outCells);

        // 假设途经无五边形（更快）；遇畸变返回 E_PENTAGON。
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridDiskUnsafe(ulong origin, int k, [In, Out] ulong[] outCells);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint maxGridRingSize(int k, out long outSize);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridRingUnsafe(ulong origin, int k, [In, Out] ulong[] outCells);

        // 距离单位 = 步数
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridDistance(ulong origin, ulong h3, out long distance);

        // 连线含两端点；size 也含端点
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridPathCellsSize(ulong start, ulong end, out long size);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gridPathCells(ulong start, ulong end, [In, Out] ulong[] outCells);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToParent(ulong h3, int parentRes, out ulong parent);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToChildrenSize(ulong h3, int childRes, out long outSize);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToChildren(ulong h3, int childRes, [In, Out] ulong[] children);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToCenterChild(ulong h3, int childRes, out ulong child);

        // out 长度 = 输入长度，多余槽位填 0。
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint compactCells([In] ulong[] h3Set, [In, Out] ulong[] compactedSet, long numHexes);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint uncompactCellsSize([In] ulong[] compactedSet, long numCompacted, int res, out long outSize);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint uncompactCells([In] ulong[] compactedSet, long numCompacted,
                                                   [In, Out] ulong[] outSet, long numOut, int res);

        // 纯查询：返回 int，不是错误码
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int getResolution(ulong h3);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int getBaseCellNumber(ulong h3);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int isValidCell(ulong h3);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int isPentagon(ulong h3);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int isResClassIII(ulong h3);

        // int out：1 = 邻接，0 = 不邻接
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint areNeighborCells(ulong origin, ulong destination, out int outIsNeighbor);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern uint stringToH3([MarshalAs(UnmanagedType.LPStr)] string str, out ulong h3);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]  // char* 缓冲区，传入 StringBuilder
        internal static extern uint h3ToString(ulong h3, StringBuilder str, nuint size);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint getNumCells(int res, out long outCount);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int res0CellCount();
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint getRes0Cells([In, Out] ulong[] outCells);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int pentagonCount();
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint getPentagons(int res, [In, Out] ulong[] outCells);

        // 大圆距离（H3 官方口径，球面弧长）：入参经纬是弧度
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern double greatCircleDistanceKm(ref LatLng a, ref LatLng b);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern double greatCircleDistanceRads(ref LatLng a, ref LatLng b);

        // 面积 / 边长：含五边形时须按格子精确算
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellAreaKm2(ulong h3, out double area);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint getHexagonAreaAvgKm2(int res, out double area);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint getHexagonEdgeLengthAvgKm(int res, out double length);

        // 顶点索引在多格间共享，便于无缝拼接渲染
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cellToVertexes(ulong origin, [In, Out] ulong[] vertexes);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint vertexToLatLng(ulong vertex, out LatLng point);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr describeH3Error(uint err);
    }
}
