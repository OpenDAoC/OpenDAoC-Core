#define NAVGEN

using System.Collections.Generic;
using System.IO;
using System;
using System.Linq;
using System.Collections;
using System.Threading;
using OpenTK;

namespace MNL {
  public class NiFile {
    public const uint INVALID_REF = 0xFFFFFFFF;
    public const string CMD_TOP_LEVEL_OBJECT = "Top Level Object";
    public const string CMD_END_OF_FILE = "End Of File";

    public eNifVersion Version {
      get { return Header.Version; }
    }

    public string FileName {
      get; private set;
    }

    public NiHeader Header;
    public NiFooter Footer;
    public Dictionary<uint, NiObject> ObjectsByRef;
    public bool Loaded = false;

    private NiAVObject _root;
    private Vector3 _min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
    private Vector3 _max = new Vector3(float.MinValue, float.MinValue, float.MinValue);


    // cache node types - its faster then getting the type each time... (way faster)
    private static Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();

    // private BoundingBox _boundingBox;


    public NiFile(BinaryReader reader, string fileName) {
      this.FileName = fileName;
#if NAVGEN
      LoadNiFile(reader);
#else
      GUI.ScheduleBackgroundThread(() => LoadNiFile(reader));
#endif
    }

    private void LoadNiFile(BinaryReader reader) {

      try
      {
        Header = new NiHeader(this, reader);
      }
      catch (InvalidOperationException e)
      {
        throw new InvalidDataException(e.Message, e);
      }

      ReadNiObjects(reader);
      Footer = new NiFooter(this, reader);
      reader.Dispose();
      FixRefs();
      _root = FindRoot();

      //todo: maybe move this out?
#if NAVGEN

      Loaded = true;
#else
      GUI.ScheduleGLThread(() => {

        _loaded = true;
      });
#endif
    }


    private void ReadNiObjects(BinaryReader reader) {
      ObjectsByRef = new Dictionary<uint, NiObject>();

      var i = 0;
      while (true) {
        var type = "";
        if (Version >= eNifVersion.VER_5_0_0_1) {
          if (Version <= eNifVersion.VER_10_1_0_106) {
            if (reader.ReadUInt32() != 0) {
              throw new Exception("Check value is not zero! Invalid file?");
            }
          }
          type = Header.BlockTypes[Header.BlockTypeIndex[i]].Value;
        } else {
          var objTypeStrLen = reader.ReadUInt32();
          if (objTypeStrLen > 30 || objTypeStrLen < 6) {
            throw new Exception("Invalid object type string length!");
          }
          type = new string(reader.ReadChars((int)objTypeStrLen));

          if (Header.Version < eNifVersion.VER_3_3_0_13) {
            if (type == CMD_TOP_LEVEL_OBJECT)
              continue;

            if (type == CMD_END_OF_FILE)
              break;
          }
        }

        uint index;
        if (Version < eNifVersion.VER_3_3_0_13) {
          index = reader.ReadUInt32();
        } else {
          index = (uint)i;
        }

        Type csType = null;
        lock (_typeCache) {
          if (!_typeCache.TryGetValue(type, out csType)) {
            csType = Type.GetType(GetType().Namespace + "." + type);
            _typeCache.Add(type, csType);
          }
        }


        if (csType == null) {
          throw new NotImplementedException(type);
        }

        var currentObject = (NiObject)Activator.CreateInstance(csType, new object[] { this, reader });
        ObjectsByRef.Add(index, currentObject);

        if (Version < eNifVersion.VER_3_3_0_13)
          continue;

        i++;

        if (i >= Header.NumBlocks)
          break;
      }
    }

    private void FixRefs() {
      foreach (var obj in ObjectsByRef.Values) {
        FixRefs(obj);

        NiTexturingProperty prop = obj as NiTexturingProperty;
        if (prop != null) {
          FixRefs(prop.BaseTexture);
          FixRefs(prop.DarkTexture);
          FixRefs(prop.DetailTexture);
          FixRefs(prop.GlossTexture);
          FixRefs(prop.GlowTexture);
          FixRefs(prop.BumpMapTexture);
          FixRefs(prop.Decal0Texture);
          FixRefs(prop.Decal1Texture);
          FixRefs(prop.Decal2Texture);
          FixRefs(prop.Decal3Texture);

          if (prop.ShaderTextures != null) {
            foreach (var desc in prop.ShaderTextures) {
              FixRefs(desc);
            }
          }
        }
      }
    }

    private void FixRefs(object obj) {
      if (obj == null)
        return;

      foreach (var field in obj.GetType().GetFields()) {
        if (field.FieldType.Name.Contains("NiRef")) {
          if (field.FieldType.IsArray) {
            var values = (IEnumerable)field.GetValue(obj);
            if (values == null)
              continue;
            foreach (dynamic val in values) {
              val.SetRef(this);

              if (field.Name == "Children") {
                if (val.IsValid()) {
                  var child = val.Object as NiAVObject;
                  if (child == null) {
                    throw new Exception("no child");
                  }
                  child.Parent = (NiNode)obj;
                }
              }
            }
          } else {
            dynamic value = field.GetValue(obj);
            if (value == null)
              continue;
            value.SetRef(this);
          }
        }
      }
    }

    private NiAVObject FindRoot() {
      var avObj = ObjectsByRef.Values.OfType<NiAVObject>().Select(obj => obj).FirstOrDefault();

      if (avObj == null)
        return null;

      while (avObj.Parent != null)
        avObj = avObj.Parent;

      return avObj;
    }


  }
}
