# VoxFloat Windows Beta · 组件和素材来源

- [NAudio.Wasapi 和 NAudio.Core 2.2.1](https://github.com/naudio/NAudio/tree/v2.2.1)，MIT。见 [NAudio.txt](licenses/NAudio.txt)。
- [sherpa-onnx 1.12.39](https://github.com/k2-fsa/sherpa-onnx/tree/v1.12.39)，Apache-2.0，Copyright 2019–2023 Xiaomi Corporation。见 [Sherpa-ONNX.txt](licenses/Sherpa-ONNX.txt)。
- [ONNX Runtime 1.24.4](https://github.com/microsoft/onnxruntime/tree/v1.24.4)，MIT，随 sherpa-onnx 的 Windows x64 原生运行库提供。见 [许可](licenses/ONNXRuntime.txt)和[第三方声明](licenses/ONNXRuntime-ThirdParty.txt)。
- [中英流式 Zipformer 模型](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-zipformer-bilingual-zh-en-2023-02-20.tar.bz2)的随包 README 标有 Apache-2.0。原模型出处为 [pfluo/k2fsa-zipformer-chinese-english-mixed](https://huggingface.co/pfluo/k2fsa-zipformer-chinese-english-mixed)。未修改权重。模型目录只包含 INT8 编码器、FP32 解码器、FP32 连接层及词表。
- [中英混合模型的 BPE 词表](https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-bilingual-zh-en-2023-02-20/blob/main/bpe.vocab)与该模型配套。以原文件分发，用于多候选解码的热词编码。哈希与权重一起校验。
- [pinyin-data](https://github.com/mozillazg/pinyin-data) 0.16.2 的 pinyin.txt 提供离线读音数据。提取 U+3400 至 U+9FFF 范围的汉字和读法，重新排版为内嵌文本资源。© 2016 mozillazg，随附 [MIT 许可](licenses/pinyin-data.txt)。
- 下列可选模型由用户在应用内选择下载，发行包未附这些权重。来源为 [普通话 Zipformer 2025-06-30](https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-zh-int8-2025-06-30)、[英语 Zipformer 20M](https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-en-20M-2023-02-17) 及 [sherpa-onnx 中英关键词检测 3M](https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models)。下载地址、版本与 SHA-256 见 源代码中的 `src/Audio/ModelCatalog.cs`。
- [Dialogue_3DText_MiSide](https://github.com/rin-miku/Dialogue_3DText_MiSide) 是动效参考。桌面渲染代码、应用图标独立实现，没有打包 Unity 工程、游戏模型、字体、角色或声音。
- 暮色插画为本项目生成，使用 OpenAI 图像生成工具。字幕调用 Windows 已安装的系统字体。
- 测试使用的公开样音及本地生成的合成语音都没有放进发行包。
- Windows 自包含包内含 .NET Runtime 和 Windows Desktop Runtime。安装目录下的 `licenses` 中提供对应版本的许可及第三方声明。
- 安装包由 [Inno Setup](https://jrsoftware.org/isinfo.php) 构建。工具本身不随程序分发。
