/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using sanCore.core;


namespace sanCore
{
    public class Manager
    {
        // Admin variables
        private static bool isAdminLoggedIn = false;
        private static string adminUsername = "admin";
        private static string adminPassword = "123";

        public static void AdminAccess()
        {
            if (isAdminLoggedIn)
            {
                // Admin already logged in
                return;
            }
            Term.ForegroundColor = ConsoleColor.Yellow;
            Term.WriteLine("Enter admin username: ");
            Term.ReadLine(username =>
            {
                Term.ForegroundColor = ConsoleColor.Yellow;
                Term.WriteLine("Enter admin password: ");
                Term.ReadLine(password => CheckLogin(username, password));
            });
        }

        private static void CheckLogin(string enteredAdminUsername, string enteredAdminPassword)
        {
            if (enteredAdminUsername == adminUsername && enteredAdminPassword == adminPassword)
            {
                Term.ForegroundColor = ConsoleColor.Green;
                isAdminLoggedIn = true;
                Term.WriteLine("Admin Access Granted");
                Term.ResetColor();
            }
            else
            {
                Kernel.error("Admin Access Denied.");
            }
        }

        public static void AdminLogout()
        {
            if (isAdminLoggedIn)
            {
                Term.ForegroundColor = ConsoleColor.DarkMagenta;
                isAdminLoggedIn = false;
                Term.WriteLine("Admin logged out.");
                Term.ResetColor();
            }
            else
            {
                Kernel.error("No admin currently logged in.");
            }
        }

        public static bool IsAdminLoggedIn()
        {
            return isAdminLoggedIn;
        }
    }
}
