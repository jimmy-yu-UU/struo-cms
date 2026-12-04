// camelCase route/collection name for the framework's `[CmsCollection("Language")]` entity.
export const LANGUAGE_COLLECTION = 'language'

// Framework collections with dedicated RBAC editors on the generic item form.
export const ROLE_COLLECTION = 'role'
export const USER_COLLECTION = 'user'

// The collection every file, image and files field points at.
export const FILE_COLLECTION = 'file'

// The media-library folders a file's folderId links. The permission map from /auth/me is keyed by the
// collection's name exactly as written, so lookups must use this spelling.
export const MEDIA_FOLDER_COLLECTION = 'mediaFolder'

// Name of the seeded role every caller holds as a permission floor (the API resolves it by this name).
export const PUBLIC_ROLE_NAME = 'public'

// Hidden junction collections that follow the grant of the collection that owns them (a role
// assignment is a write on `user`, a role's grants a write on `role`), so they get no matrix row.
export const GOVERNED_JUNCTIONS: readonly string[] = ['userRole', 'permission']
