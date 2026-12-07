# Reference sample (StayHub – Homepage Tour List)

**Function Details**
**Preconditions**
- The Guest or Customer can access the StayHub homepage.
- Public tour data must exist in the system.
- Only active and publicly visible tours are available to be displayed on the homepage.

**Process**
1. **Access Homepage:**
   - The Guest or Customer opens the StayHub homepage.
2. **Load Homepage Tour List:**
   - The system sends a request to retrieve active tours for the homepage tour list section.
3. **Retrieve Tour Information:**
   - The server retrieves tour information from the database, including tour name, destination, image, duration, rating, and starting price.
4. **Display Featured Tour:**
   - The system displays the main featured tour card with a large image, labels, destination, duration, tour name, and starting price.
5. **Display Additional Tours:**
   - The system displays additional recommended tour items in a compact list beside the featured tour card.
6. **View Tour Information:**
   - The Guest or Customer reviews the available tours shown on the homepage.
7. **Open Tour Details or View More Tours:**
   - The user can select a tour card to view its details or click the "View All" button to navigate to the full tour list page.

**Postconditions**
- The Guest or Customer successfully views the homepage tour list.
- If the user selects a tour, the system navigates to the selected tour detail page.
- If the user selects "View All", the system navigates to the full tour list or search page.

**Error Handling**
- **No Tours Available:** Display a message such as "No tours available at the moment."
- **Tour Data Could Not Be Loaded:** Display an error notification such as "Unable to load tours. Please try again later."
- **Image Loading Failure:** Display a default placeholder image while keeping the remaining tour information visible.
- **Unexpected Errors:** Display a generic error notification such as "An unexpected error occurred. Please try again."

**Security Measures**
- Only active and publicly visible tours are displayed to Guests and Customers.
- Inactive, hidden, or internal tour records must not be shown on the homepage.
- Tour price and schedule information must be retrieved from the server to prevent client-side data manipulation.
- User-specific actions such as booking or saving a tour to wishlist must require authentication.

[Screen picture]
Figure: Homepage Tour List
