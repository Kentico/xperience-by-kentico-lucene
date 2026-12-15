using System;
using System.Data;
using System.Collections.Generic;
using System.Linq;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Lucene.Core;

[assembly: RegisterObjectType(typeof(LuceneContentTypeItemInfo), LuceneContentTypeItemInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Lucene.Core
{
    /// <summary>
    /// Data container class for <see cref="LuceneContentTypeItemInfo"/>.
    /// </summary>
    public partial class LuceneContentTypeItemInfo : AbstractInfo<LuceneContentTypeItemInfo, IInfoProvider<LuceneContentTypeItemInfo>>, IInfoWithId, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolucene.lucenecontenttypeitem";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<LuceneContentTypeItemInfo>), OBJECT_TYPE, "KenticoLucene.LuceneContentTypeItem", "LuceneContentTypeItemId", null, "LuceneContentTypeItemGuid", null, "LuceneContentTypeItemContentTypeName", null, null, null)
        {
            TouchCacheDependencies = true,
            DependsOn = new List<ObjectDependency>()
            {
                new ObjectDependency("LuceneContentTypeItemIncludedPathItemId", "kenticolucene.luceneincludedpathitem", ObjectDependencyEnum.Required),
                new ObjectDependency("LuceneContentTypeItemIndexItemId", "kenticolucene.luceneindexitem", ObjectDependencyEnum.Required),
            },
        };


        /// <summary>
        /// Lucene content type item id.
        /// </summary>
        [DatabaseField]
        public virtual int LuceneContentTypeItemId
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(LuceneContentTypeItemId)), 0);
            set => SetValue(nameof(LuceneContentTypeItemId), value);
        }


        /// <summary>
        /// Lucene content type item content type name.
        /// </summary>
        [DatabaseField]
        public virtual string LuceneContentTypeItemContentTypeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(LuceneContentTypeItemContentTypeName)), String.Empty);
            set => SetValue(nameof(LuceneContentTypeItemContentTypeName), value);
        }


        /// <summary>
        /// Lucene content type item included path item id.
        /// </summary>
        [DatabaseField]
        public virtual int LuceneContentTypeItemIncludedPathItemId
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(LuceneContentTypeItemIncludedPathItemId)), 0);
            set => SetValue(nameof(LuceneContentTypeItemIncludedPathItemId), value);
        }


        /// <summary>
        /// Lucene content type item guid.
        /// </summary>
        [DatabaseField]
        public virtual Guid LuceneContentTypeItemGuid
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(LuceneContentTypeItemGuid)), Guid.Empty);
            set => SetValue(nameof(LuceneContentTypeItemGuid), value);
        }


        /// <summary>
        /// Lucene content type item index item id.
        /// </summary>
        [DatabaseField]
        public virtual int LuceneContentTypeItemIndexItemId
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(LuceneContentTypeItemIndexItemId)), 0);
            set => SetValue(nameof(LuceneContentTypeItemIndexItemId), value);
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
        /// Creates an empty instance of the <see cref="LuceneContentTypeItemInfo"/> class.
        /// </summary>
        public LuceneContentTypeItemInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="LuceneContentTypeItemInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public LuceneContentTypeItemInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}