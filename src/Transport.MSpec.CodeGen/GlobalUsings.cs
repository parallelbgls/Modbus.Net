global using System;
global using System.Collections.Generic;
// 链接进来的 Transport.MSpec 解析器源码在错误监听签名里用到 TextWriter，
// 引擎工程靠 ImplicitUsings 解析；分析器工程（netstandard2.0，ImplicitUsings=disable）没有，
// 这里全局补上 System.IO，避免为共享源码再加 using。
global using System.IO;
global using System.Linq;
