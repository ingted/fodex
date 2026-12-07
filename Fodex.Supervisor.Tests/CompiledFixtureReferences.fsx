// FSI 仍執行各測試檔目前的 assertions，只讓 fixture/registry/scope 保持單一 CLR 身分。
// 原本 native fixture 就需要先 build 此測試專案以取得 fixture exe；此處不自動 build。
// 預設 Debug；automation 的 --define:RELEASE 選完整 Release output。
#if INTERACTIVE
#if RELEASE
#load "../Fodex.Supervisor/SupervisorReferences.fsx"
#I "bin/Release/net10.0/win-x64"
#else
#load "../Fodex.Supervisor/M017References.fsx"
#I "bin/Debug/net10.0/win-x64"
#endif
#r "Expecto.dll"
#r "Fodex.Supervisor.Tests.dll"
#endif
