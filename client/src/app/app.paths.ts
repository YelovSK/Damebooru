export const AppPaths = {
    login: 'login',
    serverUnreachable: 'server-unreachable',
    posts: 'posts',
    post: 'post',
    libraries: 'libraries',
    tags: 'tags',
    help: 'help',
    tagCategories: 'tag-categories',
    stats: 'stats',
    settings: {
        root: 'settings'
    },
    jobs: 'jobs',
    logs: 'logs',
    duplicates: 'duplicates',
    lookup: 'lookup',
    inbox: 'inbox',
    libraryExplorer: 'explorer'
} as const;

// Helper to build array commands for Router.navigate or [routerLink]
export const AppLinks = {
    login: () => ['/', AppPaths.login],
    posts: () => ['/', AppPaths.posts],
    post: (id: string | number) => ['/', AppPaths.post, id],
    libraries: () => ['/', AppPaths.libraries],
    tags: () => ['/', AppPaths.tags],
    help: () => ['/', AppPaths.help],
    tagCategories: () => ['/', AppPaths.tags, 'categories'],
    stats: () => ['/', AppPaths.stats],
    settings: () => ['/', AppPaths.settings.root],
    jobs: () => ['/', AppPaths.jobs],
    logs: () => ['/', AppPaths.logs],
    duplicates: () => ['/', AppPaths.duplicates],
    inbox: () => ['/', AppPaths.inbox],
    libraryExplorer: (libraryId: string | number) => ['/', AppPaths.libraries, libraryId, AppPaths.libraryExplorer],
};
