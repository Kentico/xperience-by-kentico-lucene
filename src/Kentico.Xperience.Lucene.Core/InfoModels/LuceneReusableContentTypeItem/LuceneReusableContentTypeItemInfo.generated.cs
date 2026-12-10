using System;
using System.Data;
using System.Collections.Generic;
using System.Linq;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Lucene.Core;

[assembly: RegisterObjectType(typeof(LuceneReusableContentTypeItemInfo), LuceneReusableContentTypeItemInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Lucene.Core
{
    /// <summary>
    /// Data container class for <see cref="LuceneReusableContentTypeItemInfo"/>.
    /// </summary>
    public partial class LuceneReusableContentTypeItemInfo : AbstractInfo<LuceneReusableContentTypeItemInfo, IInfoProvider<LuceneReusableContentTypeItemInfo>>, IInfoWithId, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolucene.lucenereusablecontenttypeitem";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<LuceneReusableContentTypeItemInfo>), OBJECT_TYPE, "KenticoLucene.LuceneReusableContentTypeItem", "LuceneReusableContentTypeItemId", null, "LuceneReusableContentTypeItemGuid", null, "LuceneReusableContentTypeItemContentTypeName", null, null, null)
        {
            TouchCacheDependencies = true,
            DependsOn = new List<ObjectDependency>()
            {
                new ObjectDependency("LuceneReusableContentTypeItemIndexItemId", "kenticolucene.luceneindexitem", ObjectDependencyEnum.Required),
            },
        };


        /// <summary>
        /// Lucene reusable content type item id.
        /// </summary>
        [DatabaseField]
        public virtual int LuceneReusableContentTypeItemId
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(LuceneReusableContentTypeItemId)), 0);
            set => SetValue(nameof(LuceneReusableContentTypeItemId), value);
        }


        /// <summary>
        /// Lucene reusable content type item content type name.
        /// </summary>
        [DatabaseField]
        public virtual string LuceneReusableContentTypeItemContentTypeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(LuceneReusableContentTypeItemContentTypeName)), String.Empty);
            set => SetValue(nameof(LuceneReusableContentTypeItemContentTypeName), value);
        }


        /// <summary>
        /// Lucene reusable content type item guid.
        /// </summary>
        [DatabaseField]
        public virtual Guid LuceneReusableContentTypeItemGuid
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(LuceneReusableContentTypeItemGuid)), Guid.Empty);
            set => SetValue(nameof(LuceneReusableContentTypeItemGuid), value);
        }


        /// <summary>
        /// Lucene reusable content type item index item id.
        /// </summary>
        [DatabaseField]
        public virtual int LuceneReusableContentTypeItemIndexItemId
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(LuceneReusableContentTypeItemIndexItemId)), 0);
            set => SetValue(nameof(LuceneReusableContentTypeItemIndexItemId), value);
        }


        /// <summary>
        /// Deletes the object using appropriate provider.
        /// </summary>
        protected override void DeleteObject()
        {
            Provider.Delete(this);
        }


        /// <summary>
        /// Updates the object using appropriate provider.
        /// </summary>
        protected override void SetObject()
        {
            Provider.Set(this);
        }


        /// <summary>
        /// Creates an empty instance of the <see cref="LuceneReusableContentTypeItemInfo"/> class.
        /// </summary>
        public LuceneReusableContentTypeItemInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="LuceneReusableContentTypeItemInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public LuceneReusableContentTypeItemInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}