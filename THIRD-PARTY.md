# Third-party licenses

The MIT license in [LICENSE](LICENSE) covers only the original ImageAnonymizer code—not its dependencies or models.

| Component | License | Links |
|---|---|---|
| ONNX Runtime 1.32.0 | MIT plus bundled notices | [License](https://github.com/microsoft/onnxruntime/blob/v1.32.0/LICENSE), [Notices](https://github.com/microsoft/onnxruntime/blob/v1.32.0/ThirdPartyNotices.txt) |
| SkiaSharp 4.159.0 | MIT plus native notices | [Package](https://www.nuget.org/packages/SkiaSharp/4.159.0), [Source](https://github.com/mono/SkiaSharp) |
| Photino.NET 4.0.16 / Photino.Native 4.0.22 | Apache-2.0 | [License](https://github.com/tryphotino/photino.NET/blob/master/LICENSE) |
| YuNet 2023mar | MIT | [Model license](https://github.com/opencv/opencv_zoo/blob/main/models/face_detection_yunet/LICENSE) |
| RT-DETRv2 plate model | Apache-2.0 | [Model card](https://huggingface.co/Topurrra/rtdetr-license-plate-detection-onnx/blob/aecb24a78e31cea03f59b83156d55dde84f20d94/README.md) |
| .NET / ASP.NET Core | MIT plus third-party notices | [Runtime notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT), [ASP.NET notices](https://github.com/dotnet/aspnetcore/blob/main/THIRD-PARTY-NOTICES.txt) |
| Microsoft.Extensions.Hosting.WindowsServices 11.0.1 | MIT | [Package](https://www.nuget.org/packages/Microsoft.Extensions.Hosting.WindowsServices/11.0.1), [Source](https://github.com/dotnet/runtime/tree/main/src/libraries/Microsoft.Extensions.Hosting.WindowsServices) |

## Redistribution and release checks

Keep the required notices when distributing the app: MIT notices, the Apache-2.0 license and any NOTICE files. Mark modified upstream files. The plate model derives from PekingU/rtdetr_v2_r18vd; the author reports Open Images V7 training data (CC-BY-2.0 images, CC-BY-4.0 annotations). The data itself isn’t included, and its rights haven’t been independently audited.

Before enabling releases, review transitive and native notices, verify both model checksums, and test positive detections on supported platforms. `scripts/Publish.App.ps1` collects available notices; get anything missing from upstream. Apache-2.0 text is in `licenses/`.
