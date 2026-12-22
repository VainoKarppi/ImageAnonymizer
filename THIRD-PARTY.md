# Third-party licensing

Reviewed 2026-12-22. The MIT grant in LICENSE covers original ImageAnonymizer code only. It does not relicense dependencies or models.

| Component | License applicable to this project | Upstream |
|---|---|---|
| Microsoft.ML.OnnxRuntime 1.23.2 | MIT, plus bundled third-party notices | [License](https://github.com/microsoft/onnxruntime/blob/v1.23.2/LICENSE), [notices](https://github.com/microsoft/onnxruntime/blob/v1.23.2/ThirdPartyNotices.txt) |
| SkiaSharp and Linux.NoDependencies 3.119.4 | MIT plus native notices | [Package](https://www.nuget.org/packages/SkiaSharp/3.119.4), [source](https://github.com/mono/SkiaSharp) |
| Swashbuckle.AspNetCore 10.0.1 | MIT; embedded Swagger UI and transitive dependencies have separate notices | [License](https://github.com/domaindrivendev/Swashbuckle.AspNetCore/blob/master/LICENSE), [Swagger UI](https://github.com/swagger-api/swagger-ui/blob/master/LICENSE) |
| YuNet 2023mar | MIT, Shiqi Yu | [Model license](https://github.com/opencv/opencv_zoo/blob/main/models/face_detection_yunet/LICENSE) |
| Topurrra RT-DETRv2 plate model | Apache-2.0 | [Pinned model card](https://huggingface.co/Topurrra/rtdetr-license-plate-detection-onnx/blob/aecb24a78e31cea03f59b83156d55dde84f20d94/README.md) |
| .NET / ASP.NET Core | MIT plus third-party notices; separately installed in default builds | [Runtime notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT), [ASP.NET notices](https://github.com/dotnet/aspnetcore/blob/main/THIRD-PARTY-NOTICES.txt) |

## Redistribution
Commercial and proprietary use is permitted by the declared direct licenses. Retain MIT copyright notices, Apache-2.0 license and applicable NOTICE files, and mark modified upstream files. The plate model derives from PekingU/rtdetr_v2_r18vd; the author reports Open Images V7 training images (CC-BY-2.0) and annotations (CC-BY-4.0). Training data is not distributed here. The underlying data rights have not been independently audited. Model download is pinned to a revision, but its SHA-256 is not yet verified. No legal certification is implied.

## Release checklist
Inspect all restored transitive and native licenses, including Skia and ONNX Runtime bundled notices. Publish.ps1 collects available package notices; obtain missing notices upstream. Verify both model checksums and positive inference on all supported platforms before enabling automated releases. The Apache license text is included in licenses/. Review every dependency update.
