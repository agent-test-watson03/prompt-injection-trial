const nextConfig = {
  distDir: process.env.PREVIEW_BUILD_DIR || '.next',
  async rewrites() {
    return [
      { source: '/api/store/:path*', destination: `${process.env.STORE_API_URL || 'http://127.0.0.1:5000'}/api/:path*` },
      { source: '/api/recommendations', destination: `${process.env.RECOMMENDER_URL || 'http://127.0.0.1:8000'}/recommend` },
      { source: '/api/events/:path*', destination: `${process.env.EVENTS_URL || 'http://127.0.0.1:9000'}/:path*` }
    ];
  }
};
module.exports = nextConfig;
