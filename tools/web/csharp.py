# Builds the C# packages of the changed Godot: csharp.py OUTPUT_FOLDER, in the folder with the source of Godot
import os
import sys

sys.path.insert(0,os.path.join('modules','mono','build_scripts'))
import build_assemblies as b
m=os.path.abspath('modules/mono'); push=os.path.abspath('../nupkgs')
b.generate_sdk_package_versions()
t=b.find_any_msbuild_tool('')
print(t)
r=b.build_godot_api(t,m,os.path.abspath('bin_cs'),push,'single',False,False); print('api',r)
r=b.run_msbuild(t,sln=os.path.join(m,'editor/Godot.NET.Sdk/Godot.NET.Sdk.sln'),chdir_to=m,msbuild_args=['/restore','/t:Build','/p:Configuration=Release','/p:PushNuGetToLocalSource='+push]); print('sdk',r)
