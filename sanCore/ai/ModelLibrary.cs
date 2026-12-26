/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using sanCore.core;

namespace sanCore.ai
{
    public sealed class ModelFile
    {
        public string Path;
        public string Name;
        public long SizeMB;

        /// <summary>Whether it is a model for programming, such as Qwen2.5-Coder.</summary>
        public bool IsForPrograms => Name.Contains("coder", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Finds model files: *.gguf on a disk or USB stick, at the top or in the folder 'models'.</summary>
    public static class ModelLibrary
    {
        private const string Extension = ".gguf";
        private const string FolderName = "models";

        public static List<ModelFile> List()
        {
            List<ModelFile> models = new List<ModelFile>();
            foreach (Volume volume in Volumes.All)
            {
                if (volume.IsMounted)
                {
                    AddFrom(volume.Path, models);
                    AddFrom(FileTools.Join(volume.Path, FolderName), models);
                }
            }

            return models;
        }

        private static void AddFrom(string folder, List<ModelFile> models)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (string path in Directory.GetFiles(folder))
            {
                if (path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                {
                    models.Add(new ModelFile { Path = path, Name = FileTools.NameOf(path), SizeMB = new FileInfo(path).Length >> 20 });
                }
            }
        }
    }
}
